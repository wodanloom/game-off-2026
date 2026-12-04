using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Behavior;
using UnityEngine;
using Unity.Properties;
using Object = UnityEngine.Object;

// Runs its children in order like a Sequence, then hands the finished conversation to the Schedule Entry above. Under an
// On Player (nearer than any Schedule Entry) it's played when that fires instead (see On Player); Auto Starts and
// Storyline If Missed don't apply then.
[Serializable, GeneratePropertyBag]
[NodeDescription(name: "New Conversation Interaction", story: "ConversationId[ConversationId] or [ConversationObject]", category: "Flow", id: "24279c22a077ea02a4a616f28ee440ec")]
public partial class ConversationInteractionModifier : InOrderComposite, IUsesScheduleEntry
{
    [SerializeReference] public BlackboardVariable<string> ConversationId;
    // Optional starting lines; it's copied, so the asset itself is never changed.
    [SerializeReference] public BlackboardVariable<Conversation> ConversationObject;
    // Set on this NPC and the conversation's other speakers when it doesn't reach its destination, or they don't all
    // arrive, before the Schedule Entry's hours end. Empty: nothing is set.
    [SerializeReference] public BlackboardVariable<StorylineAsset> StorylineIfMissed;
    // One Shot: once the player has heard it to the end, the NPC no longer offers it (nor a copy with its Conversation Id).
    [SerializeReference] public BlackboardVariable<ConversationRepeat> Repeat = new(ConversationRepeat.Looping);
    // On: until it's heard, it starts by itself, as if the player had pressed Q, once the NPC is ready to interact and on
    // screen and no other conversation is running. After that, Repeat decides if Q can play it again.
    [SerializeReference] public BlackboardVariable<bool> AutoStarts = new(false);

    private ScheduleEntryModifier m_ScheduleEntry;
    [NonSerialized] private OnPlayerModifier m_OnPlayer; // set when it's played by an On Player
    private Conversation m_Conversation;
    private InteractionWait m_Wait; // what the Set nodes below wait for

    private AutomaticConversation m_AutoChatter;
    private bool m_LastLineCanReply;
    [NonSerialized] private List<List<ConditionModifier>> m_LineWhens; // the Whens around each line, in line order
    [NonSerialized] private Node m_LastFrom; // the Say that added the last line

    public void SetScheduleEntry(ScheduleEntryModifier entry) => m_ScheduleEntry = entry;
    public ScheduleEntryModifier GetScheduleEntry() => m_ScheduleEntry;
    public Conversation GetConversation() => m_Conversation;
    public void AddStartSound(string sound, float delay) => m_Conversation.startSounds.Add((sound, delay));

    // from an On Song below; applied once every line is added, to each line that can end the conversation.
    public void MakeLastLineCanReply() => m_LastLineCanReply = true;

    internal void AddDelayedEffect(DelayedEffect effect) => m_Wait.effects.Add(effect);

    internal void AddChatterWait(ChatterWait chatter) => m_Wait.chatter.Add(chatter);

    // Each added line is its own step, after any lines from the Conversation Object.
    public void AddLine(ConversationLine line, Node from, bool withPrevious = false)
    {
        var lines = m_Conversation.lines;
        line.step = lines.Count == 0 ? 0 : lines[lines.Count - 1].step + (withPrevious ? 0 : 1);
        // the Waits above a Say hold back its first line
        if (from != m_LastFrom) line.delaySeconds += NodeContext.WaitAbove(from, typeof(ConversationInteractionModifier)).seconds;
        m_LastFrom = from;
        lines.Add(line);
        m_LineWhens.Add(NodeContext.WhensBetween(from, this));
    }

     public void AddAutoChatter(AutomaticLine line)
    {
        var lines = m_AutoChatter.lines;
        // line.step = lines.Count == 0 ? 0 : lines[lines.Count - 1].step + 1;
        lines.Add(line);
    }


    protected override Status OnStart()
    {
        m_OnPlayer = NodeContext.AllAbove<Node>(this).Find(node => node is OnPlayerModifier || node is ScheduleEntryModifier) as OnPlayerModifier;
        if (m_ScheduleEntry == null && m_OnPlayer == null)
        {
            LogFailure("Conversation Interaction must be under a Schedule Entry or an On Player.", isError: true);
            return Status.Failure;
        }
        if (m_OnPlayer == null && !m_ScheduleEntry.ClaimInteraction(this))
            LogFailure("A Schedule Entry holds one conversation, so only the last Conversation Interaction under it is used.", isError: true);

        m_LastLineCanReply = false;
        m_LastFrom = null;
        Conversation start = ConversationObject.ValueOrDefault();
        m_Conversation = start != null ? Object.Instantiate(start) : ScriptableObject.CreateInstance<Conversation>();
        m_Conversation.source = start;
        (m_Conversation.waitSeconds, m_Conversation.missesIfWaiting) = NodeContext.WaitAbove(this, typeof(ScheduleEntryModifier), typeof(OnPlayerModifier));
        m_LineWhens = m_Conversation.lines.ConvertAll(_ => new List<ConditionModifier>());
        string id = ConversationId.ValueOrDefault();
        if (!string.IsNullOrWhiteSpace(id)) m_Conversation.id = id.Trim();
        StorylineAsset missed = StorylineIfMissed.ValueOrDefault();
        if (missed != null) m_Conversation.storylineIfMissed = missed;
        m_Conversation.oneShot = Repeat.ValueOrDefault() == ConversationRepeat.OneShot;
        m_Conversation.triggered = m_OnPlayer != null;
        if (m_OnPlayer != null)
        {
            // Not tied to an entry or hours: the Set nodes below wait only for the player to hear it. A reset cycle drops
            // them, unless the NPC keeps its state across cycles.
            m_Wait = new InteractionWait
            {
                owner = GameObject.TryGetComponent(out NpcSchedule schedule) ? schedule.role : Role.Default,
                endHour = int.MaxValue,
                active = true,
            };
        }
        else
        {
            m_Conversation.autoStarts = AutoStarts.ValueOrDefault();
            m_Conversation.requirements = NodeContext.RequirementsOf(this);
            ScheduleEntry hours = m_ScheduleEntry.Resolve();
            m_Wait = new InteractionWait
            {
                owner = m_ScheduleEntry.Owner,
                entryId = m_ScheduleEntry.RuleId,
                startHour = hours.startHour,
                endHour = hours.endHour,
            };
        }

        NodeContext.HandDown<IUsesConversationInteraction>(this, user => user.SetConversationInteraction(this));
        return RunChildren();
    }

    protected override Status Finished(Status result)
    {
        var lines = m_Conversation.lines;
        for (int i = 0; m_LastLineCanReply && i < lines.Count; i++)
        {
            if (lines[i].IsDevil || !CanEnd(i)) continue;
            ConversationLine end = lines[i];
            end.type = BubbleType.CanReply;
            lines[i] = end;
        }
        if (lines.Count == 0)
        {
            Object.Destroy(m_Conversation);
            m_Conversation = null;
        }
        if (m_OnPlayer == null) m_ScheduleEntry.SetConversation(m_Conversation);
        else if (m_Conversation != null)
        {
            List<StateCondition> conditions = m_OnPlayer.TriggerConditions(this, out int startHour, out int endHour);
            NpcWorld.Instance.AddTriggeredConversation(new TriggeredConversation
            {
                owner = m_Wait.owner, conditions = conditions, startHour = startHour, endHour = endHour, conversation = m_Conversation,
            });
        }
        StartWait();
        m_LineWhens = null;
        return result;
    }

    // no later line is sure to show with it: one whose Whens are all among its own, or a When x / When not x pair
    private bool CanEnd(int i)
    {
        List<ConditionModifier> own = m_LineWhens[i];
        var oneMore = new List<ConditionModifier>();
        for (int j = i + 1; j < m_LineWhens.Count; j++)
        {
            if (m_Conversation.lines[j].IsDevil) continue; // devil tips after it, e.g. press E, don't keep the talk going
            List<ConditionModifier> more = m_LineWhens[j].FindAll(w => !own.Contains(w));
            if (more.Count == 0) return false;
            if (more.Count == 1) oneMore.Add(more[0]);
        }
        return !oneMore.Exists(a => oneMore.Exists(b => Opposite(a, b)));
    }

    private static bool Opposite(ConditionModifier a, ConditionModifier b)
    {
        StateCondition x = a.Condition, y = b.Condition;
        // ToString lists only the values set, so a field left empty matches one never saved
        return a is WhenModifier && b is WhenModifier && x.who == y.who && x.negate != y.negate && x.pattern.ToString() == y.pattern.ToString();
    }

    private void StartWait()
    {
        if (m_Wait.effects.Count == 0) return;
        m_Wait.conversation = m_Conversation;
        if (m_Conversation == null && m_Wait.chatter.Count == 0)
        {
            LogFailure("Conversation Interaction has no lines and no Say Auto that ends, so the Set nodes under it apply now.");
            NpcWorld.Instance.ApplyDelayed(m_Wait);
            return;
        }
        NpcWorld.Instance.AddWait(m_Wait);
    }
}
