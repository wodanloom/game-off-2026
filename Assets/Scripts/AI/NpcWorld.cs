using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Behavior;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Assertions;

public struct NpcInitalCondition
{
    public Vector3 postition;
    public InternalStateData state;
}

public class NpcWorld : MonoBehaviour
{
    // When set, every NPC under Dynamic Npcs Parent runs this graph instead of its own; the rest (e.g. hard-coded NPCs) keep theirs.
    [SerializeField] public BehaviorGraph GlobalRuleGraph;
    [Tooltip("On: the Devil keeps its own graph, even under Dynamic Npcs Parent.")]
    [SerializeField] public bool ExceptDevil = true;
    [SerializeField] public GameObject DynamicNpcsParent;


    [Tooltip("Roles whose state, rules and graph carry over when the cycle resets.")]
    [SerializeField] public List<Role> KeepAcrossCycles = new() { Role.Devil };
    [Tooltip("On: a song an NPC in Keep Across Cycles heard stays sung in that entry in later cycles, so it can't be sung there again. Off: it can be sung again each cycle.")]
    [SerializeField] public bool KeptNpcsRememberSongs = true;
    [Tooltip("Seconds the screen takes to fade to black before a requested reset (the Reset Cycle node, rewinding to the cycle's start), and to come back after. 0: resets at once.")]
    [SerializeField] public float ResetFadeSeconds = 0.7f;

    private static NpcWorld s_Instance;
    // The one placed in the scene, or a new one when there's none.
    public static NpcWorld Instance => s_Instance != null ? s_Instance
        : s_Instance = FindAnyObjectByType<NpcWorld>() ?? new GameObject(nameof(NpcWorld)).AddComponent<NpcWorld>();

    private readonly Dictionary<Role, InternalState> m_Npcs = new();
    private readonly List<Rule> m_Rules = new();
    private readonly List<SongEffect> m_SongEffects = new();
    private readonly List<InvalidSong> m_InvalidSongs = new();
    private readonly List<Chatter> m_Chatter = new();
    private readonly List<SongChatter> m_SongChatter = new();
    private readonly Dictionary<Role, Rule> m_Followed = new();
    private readonly List<InteractionWait> m_Waits = new();
    private readonly List<PlayerTrigger> m_PlayerTriggers = new();
    private readonly List<TriggeredConversation> m_Triggered = new();
    private readonly List<object> m_Heard = new(); // Conversation.HeardKey, in the order heard, so Rewind can trim it

    private int m_CycleNumber = -1;
    private bool m_ResetRequested;
    private bool m_ResetFading; // the screen is going black for the requested reset
    private bool m_ForgetsDevil, m_ForgetsJournal; // the requested reset's
    private string m_Chapter, m_ChapterName;       // the requested reset's
    private readonly HashSet<string> m_ChaptersShown = new();
    private bool m_ForgotDevil; // the last reset's
    private int m_Epoch;        // the Rewind.Epoch it last saw
    private Vector3 MainCharacterInitialPos = Vector3.zero;
    private GameObject m_mainCharacter;

    private readonly Dictionary<InternalState, NpcInitalCondition> m_InitialConditions = new();


    // Debug print
    internal static void Trace(string message) => Debug.Log($"[Rules] {message}");

    private static string Describe(Rule rule)
    {
        string conditions = string.Join(" & ", rule.conditions.Select(c => (c.who == Role.Default ? "" : $"{c.who} ") + c));
        string firstLine = rule.entry.conversation != null && rule.entry.conversation.lines.Count > 0 ? rule.entry.conversation.lines[0].text : "(no lines)";
        string priority = rule.priority != 0 ? $" priority {rule.priority}" : "";
        return $"'{rule.id}'{priority} [{(conditions.Length > 0 ? conditions : "no conditions")}] \"{firstLine}\"";
    }

    void Awake()
    {
        s_Instance = this;
        m_CycleNumber = 0;
        // UseGlobalRuleGraph();
        m_mainCharacter = GameObject.Find("Main Character");
        Assert.IsTrue(m_mainCharacter != null, "No GameObject named `Main Character` in scene with maincharacter");
        MainCharacterInitialPos = m_mainCharacter.transform.position;
        if (!m_mainCharacter.TryGetComponent(out Rewind _)) m_mainCharacter.AddComponent<Rewind>();
        if (!m_mainCharacter.TryGetComponent(out Forward _)) m_mainCharacter.AddComponent<Forward>();
        if (!m_mainCharacter.TryGetComponent(out SaveGame _)) m_mainCharacter.AddComponent<SaveGame>();
        Debug.Log($"---- NpcWorld[Awake]: maincharpos {MainCharacterInitialPos}");
        // Deactivated NPCs are left out; one with a graph registers when its Schedule Entries start.
        foreach (InternalState npc in FindObjectsByType<InternalState>(FindObjectsInactive.Exclude)) Register(npc);
    }

    // Runs before any graph starts (Awake comes before Start), so the agents start on the global graph.
    private void UseGlobalRuleGraph()
    {
        if (GlobalRuleGraph == null) return;
        if (DynamicNpcsParent == null)
        {
            Debug.LogWarning("NpcWorld has a Global Rule Graph but no Dynamic Npcs Parent, so every NPC keeps its own graph.", this);
            return;
        }
        foreach (BehaviorGraphAgent agent in DynamicNpcsParent.GetComponentsInChildren<BehaviorGraphAgent>(true))
        {
            if (ExceptDevil && agent.TryGetComponent(out NpcSchedule schedule) && schedule.role == Role.Devil) continue;
            if (agent.Graph != GlobalRuleGraph) agent.Graph = GlobalRuleGraph;
        }
    }

    // Also re-keys an NPC whose role changed since it was registered. When two share a role, one whose own graph gives it
    // Schedule Entries takes it from one that doesn't (e.g. a leftover hard-coded NPC), and an active one from one that
    // was deactivated or destroyed; otherwise the first keeps it.
    public void Register(InternalState npc)
    {
        npc.data.EnsureInitialized();

        // Its InternalState says Default until its first Schedule Entry sets the role, but its NpcSchedule already has it.
        if (npc.data.characterRole == Role.Default && npc.TryGetComponent(out NpcSchedule schedule)) npc.data.characterRole = schedule.role;
        foreach (Role old in m_Npcs.Where(pair => pair.Value == npc).Select(pair => pair.Key).ToList()) m_Npcs.Remove(old);
        Role role = npc.data.characterRole;


        m_InitialConditions.TryAdd(npc, new NpcInitalCondition { postition = npc.transform.position, state = npc.data.Clone() });
        if (m_Npcs.TryAdd(role, npc)) return;

        InternalState current = m_Npcs[role];
        bool takes = current == null || (!current.gameObject.activeInHierarchy && npc.gameObject.activeInHierarchy)
                     || (FollowsRules(npc) && !FollowsRules(current));
        if (takes) m_Npcs[role] = npc;
        if (current != null)
            Debug.LogWarning($"{npc.name} and {current.name} share the role {role}; {(takes ? npc.name : current.name)} keeps it.", takes ? npc : current);


    }


    public void RequestReset(bool forgetsDevil = false, bool forgetsJournal = false, string chapter = null, string chapterName = null)
    {
        m_ResetRequested = true;
        if (!string.IsNullOrEmpty(chapter)) (m_Chapter, m_ChapterName) = (chapter, chapterName);
        m_ForgetsDevil |= forgetsDevil; // two in one frame: the harder one wins
        m_ForgetsJournal |= forgetsJournal;
    }

    public bool ResetPending => m_ResetRequested;

    [ContextMenu("Test Chapter Reset")]
    void TestChapterReset()
    {
        m_ChaptersShown.Remove("Chapter 1");
        RequestReset(chapter: "Chapter 1", chapterName: "Clergy Blues");
    }

    // keep across cycles roles too, since a reset that forgot the devil's progress
    public bool Resets(Role role) => m_ForgotDevil || !KeepAcrossCycles.Contains(role);

    public void ResetCycle(bool forgetsDevil = false, bool forgetsJournal = false, string chapter = null, string chapterName = null)
    {
        m_CycleNumber++;
        m_ForgotDevil = forgetsDevil;
        if (forgetsDevil) m_ChaptersShown.Clear();
        if (!string.IsNullOrEmpty(chapter) && m_ChaptersShown.Add(chapter)) ScreenFade.ShowChapter(chapter, chapterName);

        m_Rules.RemoveAll(r => Resets(r.owner));
      
        m_SongEffects.RemoveAll(r => Resets(r.owner));
        m_InvalidSongs.RemoveAll(r => Resets(r.owner));
        m_Chatter.RemoveAll(r => Resets(r.owner));
        m_SongChatter.RemoveAll(r => Resets(r.owner));
        foreach (Role role in m_Followed.Keys.Where(Resets).ToList()) m_Followed.Remove(role);
        m_Waits.RemoveAll(r => Resets(r.owner));
        m_PlayerTriggers.RemoveAll(r => Resets(r.owner));
        m_Triggered.RemoveAll(r => Resets(r.owner));
        // queued in the old cycle: out of context now, but queued again as the new one starts if it's still due, e.g. the
        // Devil's first scene of a chapter, set off by the chapter change while its reset was on its way
        foreach (TriggeredConversation kept in m_Triggered.Where(t => t.queued)) kept.queued = kept.held = false;

        /// not sure of the effects of this
        var keep = new HashSet<object>(m_Rules.Where(r => r.entry.conversation != null).Select(r => r.entry.conversation.HeardKey)
                .Concat(m_Triggered.Select(t => t.conversation.HeardKey)));
        m_Heard.RemoveAll(key => !keep.Contains(key));
        // the clock starts again, so what's kept keeps its remaining Waits
        float passed = Clock;
        AdvancingClock.Instance.ResetHour();
        foreach (InteractionWait kept in m_Waits) kept.doneAt -= passed;
        foreach (InternalState kept in m_Npcs.Values.Where(npc => !Resets(npc.data.characterRole)))
        {
            kept.data.arrivedAt -= passed;
            kept.data.waitsUntil -= passed;
            kept.data.songReaction = SongReaction.None;
        }
        // restarting compiles right away and re-registers, so everyone is restored first, from a copy of m_Npcs
        List<InternalState> resets = m_Npcs.Values.Where(npc => Resets(npc.data.characterRole)).ToList();
        foreach (InternalState npc in resets) npc.data = m_InitialConditions[npc].state.Clone();
        foreach (InternalState npc in resets)
        {
            Place(npc, m_InitialConditions[npc].postition);
            if (npc.TryGetComponent(out BehaviorGraphAgent agent)) agent.Restart();
        }
        Debug.Log($"---- ResetCycle: maincharpos {MainCharacterInitialPos}");
        // an enabled CharacterController keeps its own position and its next Move would undo this
        bool hasController = m_mainCharacter.TryGetComponent(out CharacterController controller) && controller.enabled;
        if (hasController) controller.enabled = false;
        m_mainCharacter.transform.position = MainCharacterInitialPos;
        if (hasController) controller.enabled = true;
        if (Player.Runner != null) Player.Runner.NewCycle(forgetsDevil, forgetsJournal);
    }

    private static void Place(InternalState npc, Vector3 position)
    {
        if (npc.TryGetComponent(out NavMeshAgent nav) && nav.enabled) nav.Warp(position);
        else npc.transform.position = position;
    }

    // what this cycle's reset kept, taken as the cycle starts
    public void SaveTo(SaveData save)
    {
        save.cycle = m_CycleNumber;
        save.kept = m_Npcs.Where(pair => pair.Value != null && !Resets(pair.Key))
            .Select(pair => new KeptNpc { role = pair.Key, data = pair.Value.data.Clone(), position = pair.Value.transform.position }).ToList();
        save.waits = WaitsOf(save.kept).ConvertAll(wait => wait.State);
        save.heard = m_Heard.Select(Conversation.KeyText).Where(text => text != null).ToList();
    }

    // a reset into the next cycle, the saved NPCs kept as they began the saved one
    public void LoadFrom(SaveData save)
    {
        foreach (KeptNpc kept in save.kept)
        {
            if (!m_Npcs.TryGetValue(kept.role, out InternalState npc) || npc == null) continue;
            npc.data = kept.data;
            npc.data.EnsureInitialized();
            Place(npc, kept.position);
        }
        List<InteractionWait> waits = WaitsOf(save.kept);
        if (waits.Count == save.waits.Count) // else the graphs changed since
            for (int i = 0; i < waits.Count; i++) waits[i].State = save.waits[i];
        m_Heard.AddRange(Conversation.KeysOf(save.heard));
        m_CycleNumber = save.cycle; // counted up by the reset, so the graphs compile again
        ResetCycle();
        KeepTriggers((owner, _) => !Resets(owner)); // as through a reset, kept ones don't fire on what they already saw
    }

    private List<InteractionWait> WaitsOf(List<KeptNpc> kept) => m_Waits.FindAll(wait => kept.Exists(npc => npc.role == wait.owner));

    private static bool FollowsRules(InternalState npc) => npc.TryGetComponent(out NpcSchedule schedule) && schedule.followsRules;

    public bool Has(Role role) => m_Npcs.ContainsKey(role);

    public int Cycle => m_CycleNumber;

    public bool TryGetNpc(Role role, out InternalState npc) => m_Npcs.TryGetValue(role, out npc);

    public IReadOnlyDictionary<Role, InternalState> Npcs => m_Npcs;

    public bool TryGetFollowed(Role role, out ScheduleEntry entry)
    {
        bool found = m_Followed.TryGetValue(role, out Rule rule) && rule != null;
        entry = found ? rule.entry : default;
        return found;
    }

    // NPCs without rules ( old NpcTest graphs) keep using their Inspector schedule.
    public bool HasRules(Role role) => m_Rules.Exists(rule => rule.owner == role);

    public void AddRule(Rule rule)
    {
        if (m_Rules.Exists(r => r.owner == rule.owner && r.id == rule.id)) Debug.LogWarning($"{rule.owner} has two rules called '{rule.id}'.");
        m_Rules.Add(rule);
    }

    public void AddSongEffect(SongEffect effect) => m_SongEffects.Add(effect);

    public void AddPlayerTrigger(PlayerTrigger trigger) => m_PlayerTriggers.Add(trigger);

    public void AddTriggeredConversation(TriggeredConversation triggered) => m_Triggered.Add(triggered);

    // In graph order; the runner plays the queued ones once the player is free.
    public IReadOnlyList<TriggeredConversation> Triggered => m_Triggered;

    public void AddInvalidSong(InvalidSong invalid) => m_InvalidSongs.Add(invalid);

    public void AddChatter(Chatter chatter) => m_Chatter.Add(chatter);

    public bool HasChatter(Role role) => m_Chatter.Exists(chatter => chatter.owner == role && !chatter.FlagOnly);

    public void AddSongChatter(SongChatter chatter) => m_SongChatter.Add(chatter);

    // The first chatter of the NPC's chain.
    public bool TryGetChatter(Role role, out AutomaticConversation phase)
    {
        List<Chatter> chain = ChatterChain(role, withBefore: false, out _);
        phase = chain.Count > 0 ? chain[0].phase : default;
        return chain.Count > 0;
    }

    // What the NPC says, in order, from its Say Autos whose Whens hold, in graph order. The best matching Default ones
    // (most specific Whens) share one place, the leftmost's. Reply goes before the ones to its left (after earlier
    // Replies), Replace drops them, Insert After goes after them. withBefore: what the NPC was saying starts the chain,
    // and beforeIndex is where it ended up; -1 when a Replace or a Default dropped it.
    public List<Chatter> ChatterChain(Role role, bool withBefore, out int beforeIndex)
    {
        Chatter best = BestDefaultChatter(role);
        var chain = new List<Chatter>();
        if (withBefore) chain.Add(s_Before);
        int replies = 0;
        bool placedDefault = false;
        foreach (Chatter chatter in m_Chatter)
        {
            if (chatter.owner != role || !Holds(role, chatter.conditions)) continue;
            switch (chatter.phase.mode)
            {
                case AutoSayMode.Default:
                    if (placedDefault) break;
                    placedDefault = true;
                    chain.Remove(s_Before);
                    chain.Add(best);
                    break;
                case AutoSayMode.Replace:
                    chain.Clear();
                    replies = 0;
                    chain.Add(chatter);
                    break;
                case AutoSayMode.Reply:
                    chain.Insert(Math.Min(replies++, chain.Count), chatter);
                    break;
                default:
                    chain.Add(chatter);
                    break;
            }
        }
        chain.RemoveAll(c => c != s_Before && c.FlagOnly);
        beforeIndex = chain.IndexOf(s_Before);
        chain.Remove(s_Before);
        WarnForever(chain);
        return chain;
    }

    private static readonly Chatter s_Before = new(); // stands for what the NPC was saying before the chain
    private readonly HashSet<Chatter> m_WarnedForever = new();

    private Chatter BestDefaultChatter(Role role)
    {
        Chatter best = null;
        foreach (Chatter chatter in m_Chatter)
        {
            if (chatter.owner != role || chatter.phase.mode != AutoSayMode.Default || chatter.FlagOnly || !Holds(role, chatter.conditions)) continue;
            if (best == null || Outranks(chatter.conditions, best.conditions)) best = chatter;
        }
        return best;
    }

    private void WarnForever(List<Chatter> chain)
    {
        for (int i = 0; i < chain.Count - 1; i++)
        {
            if (chain[i].phase.loopTimes > 0 || !m_WarnedForever.Add(chain[i])) continue;
            Debug.LogWarning($"{chain[i].owner}'s Say Auto \"{chain[i].phase.lines[0].text}\" says its lines forever, so the chatter after it in its chain never plays.");
        }
    }

    private bool InChain(Chatter chatter) => ChatterChain(chatter.owner, withBefore: false, out _).Contains(chatter);

    public void AddWait(InteractionWait wait) => m_Waits.Add(wait);

    // In graph order, each checking its Whens now, so one can change what a later one checks. A Wait above a Set holds it
    // that long after the one before it, unless all.
    public void ApplyDelayed(InteractionWait wait, bool all = true)
    {
        float at = wait.doneAt;
        for (int i = 0; i < wait.effects.Count; i++)
        {
            DelayedEffect delayed = wait.effects[i];
            at += delayed.seconds;
            if (i < wait.applied) continue;
            if (!all && Clock < at) return;
            wait.applied = i + 1;
            if (Holds(wait.owner, delayed.conditions)) Apply(wait.owner, delayed.effect);
            else Trace($"{wait.owner} skips '{delayed.effect.pattern}' after '{wait.Name}': its When doesn't hold");
        }
    }

    // The player heard it to the end. Counts for the waits on this conversation, and on the copies that share its Conversation
    // Id or Conversation Object (see HeardKey) whose NPC is following that entry now.
    public void ConversationFinished(Conversation conversation)
    {
        if (conversation == null) return;
        object key = conversation.HeardKey;
        if (!m_Heard.Contains(key)) m_Heard.Add(key);
        foreach (InteractionWait wait in m_Waits)
        {
            if (wait.done || wait.heard || wait.conversation == null) continue;
            if (wait.conversation != conversation && !(Equals(wait.conversation.HeardKey, key) && Follows(wait))) continue;
            wait.heard = true;
            Trace($"{wait.owner} heard '{wait.Name}'");
        }
    }

    public bool HasHeard(Conversation conversation) => conversation != null && m_Heard.Contains(conversation.HeardKey);

    // rewind: conversations are only ever added, so going back is trimming to an earlier count
    public int HeardCount => m_Heard.Count;
    public void ForgetHeardAfter(int count)
    {
        if (count < m_Heard.Count) m_Heard.RemoveRange(count, m_Heard.Count - count);
    }

    public IEnumerable<IRewindable> Rewindables => m_Waits.Concat<IRewindable>(m_PlayerTriggers).Concat(m_Triggered);

    public void ChatterStarted(List<AutomaticLine> lines) => UpdateChatterWaits(lines, finished: false);

    public void ChatterFinished(List<AutomaticLine> lines) => UpdateChatterWaits(lines, finished: true);

    private void UpdateChatterWaits(List<AutomaticLine> lines, bool finished)
    {
        if (lines == null) return;
        foreach (InteractionWait wait in m_Waits)
        {
            if (wait.done) continue;
            foreach (ChatterWait c in wait.chatter)
            {
                if (c.chatter.phase.lines != lines || c.finished || c.skipped) continue;
                c.started = true;
                if (!finished) continue;
                c.finished = true;
                Trace($"{wait.owner}'s Say Auto \"{lines[0].text}\" after '{wait.Name}' ended");
            }
        }
    }

    void LateUpdate()
    {
        if (CharacterTime.World == TimeState.Rewinding) return; // the restored state shows, nothing applies
        if (m_Epoch != Rewind.Epoch)
        {
            m_Epoch = Rewind.Epoch;
            KeepTriggers((_, conditions) => ReadsUnrewound(conditions));
        }
        // before anything else is checked, so nothing from the old cycle fires into the new one. It waits for the conversation
        // being listened to (e.g. one whose On Song resets the cycle), or it would carry on into the new cycle
        if (m_ResetRequested && !(Player.Runner != null && Player.Runner.Listening))
        {
            // the world stops while the screen goes black, and nothing applies meanwhile. already black (the reset key's
            // own fade): at once, and that fade brings it back
            if (!m_ResetFading && ResetFadeSeconds > 0f && ScreenFade.Alpha < 1f)
            {
                m_ResetFading = true;
                CharacterTime.SetState(TimeState.Frozen);
                ScreenFade.To(1f, ResetFadeSeconds, saving: true);
            }
            if (m_ResetFading && ScreenFade.Alpha < 1f) return;

            bool devil = m_ForgetsDevil, journal = m_ForgetsJournal;
            string chapter = m_Chapter, chapterName = m_ChapterName;
            m_ResetRequested = m_ForgetsDevil = m_ForgetsJournal = false;
            m_Chapter = m_ChapterName = null;
            ResetCycle(devil, journal, chapter, chapterName);
            if (!m_ResetFading) return;
            m_ResetFading = false;
            CharacterTime.SetState(TimeState.Running);
            ScreenFade.To(0f, ResetFadeSeconds);
            return;
        }

        bool running = CharacterTime.World == TimeState.Running;
        foreach (InteractionWait wait in m_Waits)
        {
            if (wait.done) ApplyDelayed(wait, all: false);
            if (wait.done || !wait.active || (wait.conversation != null && !wait.heard) || !ChatterDone(wait, running)) continue;
            End(wait, $"{wait.owner}'s wait for '{wait.Name}' ended, so the Set nodes after it apply", apply: true);
        }
        if (running) CheckPlayerTriggers(); // done waits stay: a rewind can make them pending again
    }

    // After a rewind, an On Player whose check didn't go back with it (fire, the journal) keeps what it sees now, so only a
    // new change fires it again: restored to before it fired, it would fire again out of context.
    private void KeepTriggers(Func<Role, List<StateCondition>, bool> which)
    {
        foreach (PlayerTrigger trigger in m_PlayerTriggers)
            if (which(trigger.owner, trigger.conditions)) trigger.held = InHours(trigger.startHour, trigger.endHour) && Holds(trigger.owner, trigger.conditions);
        foreach (TriggeredConversation triggered in m_Triggered)
            if (which(triggered.owner, triggered.conditions)) triggered.held = InHours(triggered.startHour, triggered.endHour) && Holds(triggered.owner, triggered.conditions);
    }

    private static bool ReadsUnrewound(List<StateCondition> conditions) =>
        conditions.Exists(c => c.player != null && c.player.check != null && !c.player.check.Rewinds);

    // In graph order, so a Set can change what a later one checks. Not while time is paused, e.g. in a conversation.
    private void CheckPlayerTriggers()
    {
        foreach (PlayerTrigger trigger in m_PlayerTriggers)
        {
            bool holds = InHours(trigger.startHour, trigger.endHour) && Holds(trigger.owner, trigger.conditions);
            if (holds && !trigger.held)
            {
                Trace($"{trigger.owner}'s On Player {trigger.conditions[trigger.conditions.Count - 1]} now holds, so its Set applies");
                Apply(trigger.owner, trigger.effect);
            }
            trigger.held = holds;
        }
        foreach (TriggeredConversation triggered in m_Triggered)
        {
            bool holds = InHours(triggered.startHour, triggered.endHour) && Holds(triggered.owner, triggered.conditions);
            Conversation conversation = triggered.conversation;
            if (holds && !triggered.held && !triggered.queued && !(conversation.oneShot && HasHeard(conversation)))
            {
                triggered.queued = true;
                triggered.queuedAt = Clock;
                Trace($"{triggered.owner}'s On Player {triggered.conditions[triggered.conditions.Count - 1]} now holds, so '{Label(conversation)}' is queued");
            }
            triggered.held = holds;
        }
    }

    // Once the day is over, only an Hour that starts at the day's end or later holds, e.g. one that resets the cycle then.
    private static bool InHours(int startHour, int endHour)
    {
        AdvancingClock clock = AdvancingClock.Instance;
        int hour = clock.Hour;
        if (hour == AdvancingClock.DayOver) return startHour >= clock.EndHour;
        return hour >= startHour && hour < endHour;
    }

    // its name, else its Conversation Id: one made from a Conversation Interaction with no Conversation Object has no name.
    internal static string Label(Conversation conversation)
    {
        string name = conversation.name.Replace("(Clone)", "");
        return name.Length > 0 ? name : !string.IsNullOrWhiteSpace(conversation.id) ? conversation.id : "(no name or id)";
    }

    // Once the conversation is heard. A Say Auto counts if it started, or if it hasn't but is in its NPC's chain now;
    // another NPC's that waits to be on screen and hasn't started doesn't. One with no Wait Timeout is waited for to its
    // last line; the others for at most their seconds, counted once only they are left.
    private bool ChatterDone(InteractionWait wait, bool running)
    {
        var limited = new List<ChatterWait>();
        foreach (ChatterWait c in wait.chatter)
        {
            if (c.finished || c.skipped) continue;
            if (!c.started && !InChain(c.chatter)) continue;
            if (!c.started && c.chatter.owner != wait.owner && c.chatter.phase.playWhenFirstOnScreen)
            {
                StopWaiting(wait, c, $"{c.chatter.owner} hasn't come on screen to start it");
                continue;
            }
            if (c.timeout < 0f) return false;
            limited.Add(c);
        }
        if (limited.Count == 0) return true;

        if (running) wait.idleSeconds += Time.deltaTime;
        foreach (ChatterWait c in limited)
        {
            if (wait.idleSeconds >= c.timeout) StopWaiting(wait, c, $"its Wait Timeout of {c.timeout}s ran out");
        }
        return limited.TrueForAll(c => c.skipped);
    }

    private static void StopWaiting(InteractionWait wait, ChatterWait c, string why)
    {
        c.skipped = true;
        Trace($"The Set nodes after {wait.owner}'s '{wait.Name}' stop waiting for Say Auto \"{c.chatter.phase.lines[0].text}\": {why}");
    }

    // When its entry's hours end, a wait whose conversation was heard applies its Set nodes without waiting for its
    // Say Autos, and one that wasn't is dropped. Runs before the next entry is picked, so the new storyline picks it.
    private void EndWaits(Role role, int hour)
    {
        foreach (InteractionWait wait in m_Waits)
        {
            if (!wait.Pending || wait.owner != role || !wait.HoursEnded(hour)) continue;
            if (!wait.active) End(wait, null, apply: false);
            else if (wait.conversation == null || wait.heard)
                End(wait, $"{role}'s hours for '{wait.Name}' ended, so the Set nodes after it apply without waiting for its Say Autos or Waits", apply: true, all: true);
            else End(wait, $"{role}'s hours for '{wait.Name}' ended before the player heard it, so the Set nodes after it are dropped", apply: false);
        }
    }

    // A song changing the NPC, or the NPC moving to another entry before the hours end, cancels the Set nodes still waiting.
    private void CancelWaits(Role role, Predicate<InteractionWait> which, string why)
    {
        foreach (InteractionWait wait in m_Waits)
        {
            if (wait.Pending && wait.active && wait.owner == role && which(wait))
                End(wait, $"The Set nodes after {role}'s '{wait.Name}' are cancelled: {why}", apply: false);
        }
    }

    private void End(InteractionWait wait, string why, bool apply, bool all = false)
    {
        if (!wait.done) wait.doneAt = Clock;
        wait.done = true;
        if (why != null) Trace(why);
        if (apply) ApplyDelayed(wait, all);
        else wait.applied = wait.effects.Count;
    }

    private bool Follows(InteractionWait wait) => m_Npcs.TryGetValue(wait.owner, out InternalState npc) && npc.data.routine == wait.entryId;

    // The player can sing to an NPC while at least one of its On Song reactions that work applies.
    public bool CanReactToSongs(Role listener) =>
        m_SongEffects.Exists(e => e.owner == listener && !e.losesCoherence && Holds(e.owner, e.conditions))
        || m_SongChatter.Exists(c => c.owner == listener && !c.losesCoherence && Holds(c.owner, c.conditions));

    // a song that worked can be sung to that NPC again once it follows another entry
    public bool AlreadySung(Song song, InternalState npc) =>
        npc.data.HeardIn(song, npc.data.routine, KeptNpcsRememberSongs ? null : Cycle);

    // some listener reacts to a song that none of them already heard in its entry or banned. a wrong song is never heard,
    // so it would always be left
    public bool CanStillReply(List<Role> listeners) =>
        m_SongEffects.Exists(e => !e.losesCoherence && CanStillSing(e.owner, e.song, e.conditions, listeners))
        || m_SongChatter.Exists(c => !c.losesCoherence && CanStillSing(c.owner, c.song, c.conditions, listeners));

    private bool CanStillSing(Role owner, Song song, List<StateCondition> conditions, List<Role> listeners) =>
        listeners.Contains(owner) && Holds(owner, conditions)
        && !listeners.Exists(l => IsSongInvalid(song, l) || (m_Npcs.TryGetValue(l, out InternalState npc) && AlreadySung(song, npc)));

    public bool IsSongInvalid(Song song, Role listener) =>
        m_InvalidSongs.Exists(i => i.song == song && i.owner == listener && Holds(i.owner, i.conditions));

    public const float MeetingRadius = 4f;

    public bool TrySelect(Role role, int hour, out ScheduleEntry entry)
    {
        entry = default;
        if (!m_Npcs.TryGetValue(role, out InternalState npc)) return false;

        EndWaits(role, hour);
        if (m_Followed.TryGetValue(role, out Rule waited) && MissedWhileWaiting(npc, waited, hour))
            Miss(role, waited.entry.conversation, "its Wait hadn't ended");
        Rule best = Best(role, hour, checkMeetings: true);
        if (!m_Followed.TryGetValue(role, out Rule followed) || followed != best)
        {
            m_Followed[role] = best;
            Trace($"{role} at hour {hour}, storyline {npc.data.storyline}: follows {(best != null ? Describe(best) : "nothing")}");
        }
        if (best == null) return false;

        if (npc.data.routine != best.id)
        {
            string left = npc.data.routine;
            CancelWaits(role, wait => wait.entryId == left, $"{role} moved to '{best.id}'");
            npc.data.cameFrom = left;
            npc.data.routine = best.id;
            // Not ready for the new entry's conversation until Execute Schedule gets it there.
            npc.data.interactState = InteractState.NoInteract;
            npc.data.begunOn = string.Empty;
            npc.data.waitsUntil = Clock + best.entry.waitSeconds;
        }
        foreach (InteractionWait wait in m_Waits)
        {
            if (wait.owner == role && wait.entryId == best.id) wait.active = true;
        }
        // matched, but its entry begins once the Waits above it end
        if (npc.data.begunOn != best.id)
        {
            if (Clock < npc.data.waitsUntil) return false;
            npc.data.begunOn = best.id;
            if (best.entry.waitSeconds > 0f) Trace($"{role}'s Wait before '{best.id}' ended");
            if (best.entry.appearance != PhysicalAppearance.NoValue) npc.data.physicalAppearance = best.entry.appearance;
        }
        entry = best.entry;
        return true;
    }

    private static float Clock => AdvancingClock.Instance.Seconds;

    // its entry's hours ended while the Waits above it still held it back, and one asks for the missed storyline
    private static bool MissedWhileWaiting(InternalState npc, Rule followed, int hour) =>
        followed != null && followed.entry.missesIfWaiting && npc.data.routine == followed.id
        && npc.data.begunOn != followed.id && !followed.entry.Covers(hour);

    // sets Storyline If Missed on the NPC and the conversation's other speakers, if it's set and nobody heard it after all
    public void Miss(Role role, Conversation conversation, string why)
    {
        if (conversation == null || HasHeard(conversation)) return;
        StorylineAsset missed = conversation.storylineIfMissed;
        Trace($"{role} missed \"{Label(conversation)}\": {why}" + (missed != null ? $", so it's set to {missed.Id}" : "; it has no Storyline If Missed"));
        if (missed == null) return;
        var effect = new StateEffect { who = Role.Default, pattern = new StatePattern { storyline = missed.Id } };
        Apply(role, effect);
        foreach (Role other in OtherSpeakers(conversation, role)) Apply(other, effect);
    }


    // Priority ranks first, then storyline checks, then the number of values checked; a tie goes to the rule added first.
    private Rule Best(Role role, int hour, bool checkMeetings)
    {
        Rule best = null;
        foreach (Rule rule in m_Rules)
        {
            if (rule.owner != role || !rule.entry.Covers(hour) || !Holds(role, rule.conditions, rule.id)) continue;
            if (checkMeetings && !OthersPlanToBeThere(rule, hour)) continue;
            if (best == null || Outranks(rule, best)) best = rule;
        }
        return best;
    }

    // For conversations betewwn multiple, remove self so it does not loop
    private bool OthersPlanToBeThere(Rule rule, int hour)
    {
        List<Role> others = OtherSpeakers(rule.entry.conversation, rule.owner);
        if (others.Count == 0) return true;
        if (!TryPlannedSpot(rule.owner, rule.entry, out Vector3 spot)) return false;
        string id = rule.entry.conversation.id;
        foreach (Role other in others)
        {
            // A conversation the other NPC has in its own graph too: it has to be on that entry now, not just nearby.
            if (HasConversation(other, id) && Best(other, hour, checkMeetings: false)?.entry.conversation?.id != id) return false;
            if (!TryPlannedSpot(other, hour, out Vector3 theirs)) return false;
            if (Vector3.Distance(theirs, spot) > MeetingRadius) return false;
        }
        return true;
    }

    private bool HasConversation(Role role, string id) =>
        !string.IsNullOrEmpty(id) && m_Rules.Exists(r => r.owner == role && r.entry.conversation != null && r.entry.conversation.id == id);

    private bool TryPlannedSpot(Role role, int hour, out Vector3 spot)
    {
        spot = default;
        ScheduleEntry entry;
        if (HasRules(role))
        {
            Rule best = Best(role, hour, checkMeetings: false);
            if (best == null) return false;
            entry = best.entry;
        }
        else if (!m_Npcs.TryGetValue(role, out InternalState npc) || !npc.TryGetComponent(out NpcSchedule schedule)
                 || !schedule.TryGetEntry(hour, out entry))
            return false;
        return TryPlannedSpot(role, entry, out spot);
    }

    // Where the NPC will be on this entry: its destination, else its start location if it's teleported there,
    // else where it stands now, since it won't move.
    private bool TryPlannedSpot(Role role, ScheduleEntry entry, out Vector3 spot)
    {
        GameObject place = entry.target != null ? entry.target : entry.teleportToStart ? entry.start : null;
        if (place != null)
        {
            spot = place.transform.position;
            return true;
        }
        bool found = m_Npcs.TryGetValue(role, out InternalState npc);
        spot = found ? npc.transform.position : default;
        return found;
    }

    public static List<Role> OtherSpeakers(Conversation conversation, Role host)
    {
        var others = new List<Role>();
        if (conversation == null) return others;
        foreach (ConversationLine line in conversation.lines)
        {
            // The Devil joins from anywhere, so nobody waits for it.
            if (line.speaker != host && line.speaker != Role.Default && line.speaker != Role.Devil && !others.Contains(line.speaker)) others.Add(line.speaker);
        }
        return others;
    }

    public int PlaySong(Song song, Role listener) => PlaySong(song, new[] { listener }, listener);

    // Sung to all the listeners at once, answering the CanReply bubble of one of them: each one's On Songs react. Checks
    // every effect before applying any, so one effect can't decide whether another applies. Only the reactions to the
    // answered bubble decide: a Lose Coherence one makes it the wrong song, never heard. Returns how many reactions worked,
    // so 0 costs the player coherence.
    public int PlaySong(Song song, IReadOnlyCollection<Role> listeners, Role answered)
    {
        List<SongEffect> matching = m_SongEffects.FindAll(e => e.song == song && listeners.Contains(e.owner) && Holds(e.owner, e.conditions));
        List<SongChatter> replies = m_SongChatter.FindAll(c => c.song == song && listeners.Contains(c.owner) && Holds(c.owner, c.conditions));
        int hour = AdvancingClock.Instance != null ? AdvancingClock.Instance.Hour : -1;

        // the wrong song for the answered bubble plays only that bubble's wrong-song reactions; the other listeners'
        // Lose Coherence ones never decide, nor play
        bool wrong = matching.Exists(e => e.losesCoherence && Answers(e.owner, e.conversation, answered))
                     || replies.Exists(c => c.losesCoherence && Answers(c.owner, c.conversation, answered));
        if (wrong)
        {
            matching.RemoveAll(e => !e.losesCoherence || !Answers(e.owner, e.conversation, answered));
            replies.RemoveAll(c => !c.losesCoherence || !Answers(c.owner, c.conversation, answered));
        }
        else
        {
            matching.RemoveAll(e => e.losesCoherence);
            replies.RemoveAll(c => c.losesCoherence);
        }
        if (wrong || matching.Count + replies.Count == 0)
        {
            Trace($"{song.name} sung to {answered}'s bubble at hour {hour}: the wrong song, {matching.Count + replies.Count} reaction(s)");
            foreach (SongEffect e in matching) Apply(e.owner, e.effect);
            foreach (SongChatter c in replies) Say(c, hour);
            return 0;
        }

        // An On Song with All Listeners Hear that reacted makes it heard by everyone it was sung to.
        bool everyoneHears = matching.Exists(e => e.everyoneHears) || replies.Exists(c => c.everyoneHears);
        foreach (Role listener in listeners.Distinct())
        {
            int reactions = matching.Count(e => e.owner == listener) + replies.Count(c => c.owner == listener);
            string routine = m_Npcs.TryGetValue(listener, out InternalState heard) ? heard.data.routine : "?";
            bool hears = reactions > 0 || everyoneHears;
            Trace($"{song.name} sung to {listener} at hour {hour}, routine '{routine}': {reactions} reaction(s){(hears && reactions == 0 ? ", heard with the others" : "")}");
            // After its On Songs were matched, so they see it not heard yet; before their effects, so the entry it moves to does.
            if (hears && heard != null) heard.data = heard.data.Heard(song, Cycle);
            // Its own reactions changing it take priority over the Set nodes still waiting on its conversation.
            if (matching.Exists(e => e.owner == listener && (e.effect.who == Role.Default ? e.owner : e.effect.who) == listener))
                CancelWaits(listener, wait => true, $"{song.name} changed {listener}'s state");
        }
        foreach (SongEffect e in matching) Apply(e.owner, e.effect);
        foreach (SongChatter c in replies) Say(c, hour);
        foreach (Role listener in listeners.Distinct())
        {
            bool reacted = matching.Exists(e => e.owner == listener) || replies.Exists(c => c.owner == listener);
            if ((reacted || everyoneHears) && m_Npcs.TryGetValue(listener, out InternalState heard)) heard.NotifySongWorked();
        }
        return matching.Count + replies.Count;
    }

    // a reaction to the answered NPC's bubble: its own, or one in a conversation it speaks in, as a talk's On Songs are in
    // its host's graph (the Commander's boast bubble is answered by the Duchess's On Songs)
    private static bool Answers(Role owner, Conversation conversation, Role answered) =>
        owner == answered || conversation != null && conversation.lines.Exists(line => line.speaker == answered);

    private void Say(SongChatter c, int hour)
    {
        // The song's effects may move the speaker to another entry. Follow it now, so the chatter that comes with it
        // doesn't count as new chatter and interrupt this reply straight away.
        if (hour >= 0 && HasRules(c.speaker)) TrySelect(c.speaker, hour, out _);
        if (m_Npcs.TryGetValue(c.speaker, out InternalState npc) && npc.TryGetComponent(out AutomaticChatter chatter))
        {
            Trace($"{c.speaker} {c.mode} chatter \"{c.chatter.lines[0].text}\"");
            chatter.Play(c.chatter, c.mode);
        }
        else Debug.LogWarning($"{c.speaker} has no AutomaticChatter, so its Say Auto for {c.song.name} was skipped.");
    }


    public void Apply(Role owner, StateEffect effect)
    {
        if (effect.scriptedEvent != null)
        {
            Trace($"{owner} starts scripted event {effect.scriptedEvent.name}");
            ScriptedEvents.Run(effect.scriptedEvent, owner);
            return;
        }
        if (effect.resetsCycle)
        {
            Trace($"{owner} asks for a cycle reset" + (effect.forgetsDevil ? ", forgetting the devil" : "") + (effect.forgetsJournal ? ", forgetting the journal" : ""));
            RequestReset(effect.forgetsDevil, effect.forgetsJournal, effect.chapter, effect.chapterName);
            return;
        }
        Role who = effect.who == Role.Default ? owner : effect.who;
        if (!string.IsNullOrEmpty(effect.sound))
        {
            Trace($"{who} plays {effect.sound}");
            if (m_Npcs.TryGetValue(who, out InternalState at)) Sfx.Play(effect.sound, at.transform.position);
            return;
        }
        if (m_Npcs.TryGetValue(who, out InternalState npc))
        {
            string before = npc.data.storyline;
            npc.data = effect.pattern.ApplyTo(npc.data);
            Trace($"{who} set {effect.pattern} (storyline {before} -> {npc.data.storyline})");
        }
        else Debug.LogWarning($"No NPC with role {who}, so '{effect.pattern}' was skipped.");
    }

    public bool Holds(Role owner, List<StateCondition> conditions, string candidate = null) =>
        conditions.TrueForAll(c => Holds(owner, c, candidate));

    public bool Holds(Role owner, StateCondition c, string candidate = null)
    {
        Role who = c.who == Role.Default ? owner : c.who;
        bool found = m_Npcs.TryGetValue(who, out InternalState npc);
        if (c.player != null) return c.player.Holds(found ? npc.transform : null) != c.negate;
        if (!found) return false;
        if (c.heard != null) return c.heard.Holds(npc.data) != c.negate;

        InternalStateData view = npc.data;
        // Switching to another rule means coming from the current one.
        if (who == owner && candidate != null && candidate != view.routine) view.cameFrom = view.routine;
        return c.pattern.Matches(view) != c.negate;
    }

    private static bool Outranks(Rule a, Rule b) =>
        a.priority != b.priority ? a.priority > b.priority : Outranks(a.conditions, b.conditions);

    private static bool Outranks(List<StateCondition> a, List<StateCondition> b) =>
        StoryWeight(a) != StoryWeight(b) ? StoryWeight(a) > StoryWeight(b) : Specificity(a) > Specificity(b);

    // A negated storyline ("not in X") only counts as one more value checked.
    private static int StoryWeight(List<StateCondition> conditions) =>
        conditions.Sum(c => c.negate ? 0 : (c.pattern.HasStoryline ? 1 : 0) + (c.pattern.HasPreviousStoryline ? 1 : 0));

    private static int Specificity(List<StateCondition> conditions) => conditions.Sum(c => c.Count);
}
