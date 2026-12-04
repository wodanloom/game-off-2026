using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Behavior;
using UnityEngine;

[BlackboardEnum]
public enum BubbleType
{
    Basic,
    Journal,
    Song,
    Devil,
    CanReply
}

// Whether the player can listen to a Conversation Interaction again once heard.
[BlackboardEnum]
public enum ConversationRepeat
{
    Looping, // offered every time the NPC is ready
    OneShot, // once heard to the end, it's no longer offered
}

// What skips a Devil line while it's showing. Anything but Default Skip replaces Space.
[BlackboardEnum]
public enum SkipAction
{
    DefaultSkip,   // Space
    AbsorbBubble,  // Q, takes the step's song and journal bubbles
    OpenInventory, // E, opens the song menu if the step has a CanReply line
    OnSelectSong,  // singing the right song in the menu
}

[Serializable]
public struct ConversationLine
{
    public Role speaker;
    [TextArea(2, 5)] public string text;
    public BubbleType type;
    [Tooltip("What the journal and pause menu show once this bubble is absorbed. Empty: the line's text. Bubbles with the same title count as one: once it's in the journal, they show as plain lines.")]
    [ShowIf(nameof(type), BubbleType.Journal)] public string absorbedJournalTitle;
    public Song song;
    public float seconds;
    [Tooltip("Lines next to each other with the same step show together. A line added with + gets the next step.")]
    public int step;
    [Tooltip("Seconds after its step starts before this line appears, for a speaker's first line in the step; its later lines in the step follow in turn. Space doesn't skip it. A Wait above a Say adds to it.")]
    public float delaySeconds;
    [Tooltip("Devil lines only, for now: the action that skips this line instead of Space, e.g. Absorb Bubble on a line telling the player to press Q. In a step with a Devil line, Q and E only work when its showing Devil line asks for them. A Devil journal or song line left at Default Skip waits for Q.")]
    public SkipAction skippableWithAction;
    [Tooltip("Devil lines only: the NPC whose head shows the bubble, e.g. Devil for its own body. Default: over the player.")]
    public Role above;
    // From Whens around the Say that added it, with Default already turned into that NPC's role. Null: always shown.
    [NonSerialized] public List<StateCondition> conditions;

    public bool Applies => conditions == null || NpcWorld.Instance.Holds(Role.Default, conditions);
    public bool IsDevil => speaker == Role.Devil || type == BubbleType.Devil;
}

[CreateAssetMenu(menuName = "Game/Conversation")]
public class Conversation : ScriptableObject
{
    public string id = "";
    public Role speaker = Role.Default;
    public float secondsSpeaking = 2.5f;
    public List<ConversationLine> lines = new();
    // Set on every speaker if its NPC doesn't reach the entry's destination, or they don't all arrive, before the entry's hours end. Empty: nothing.
    public StorylineAsset storylineIfMissed;
    [NonSerialized] public bool oneShot; // set by its Conversation Interaction
    [NonSerialized] public bool autoStarts; // set by its Conversation Interaction
    // The Whens between its Schedule Entry and Conversation Interaction: it's offered only while they hold.
    [NonSerialized] public List<StateCondition> requirements;
    // Under On Player: played when it fires, not offered by its NPC; its Devil lines show every time it plays.
    [NonSerialized] public bool triggered;
    // the Waits above its Conversation Interaction: offered that long after its NPC arrives, or its On Player fires
    [NonSerialized] public float waitSeconds;
    [NonSerialized] public bool missesIfWaiting; // its entry's hours ending first sets Storyline If Missed
    // The Conversation Object its Conversation Interaction copied it from, if any.
    [NonSerialized] public Conversation source;
    // FMOD events its Play Sound nodes play as it starts, each this many seconds in
    [NonSerialized] public List<(string sound, float delay)> startSounds = new();

    // What being heard is remembered by: its Conversation Id, else the Conversation Object it was copied from, so every
    // NPC's copy of one conversation counts as heard together.
    public object HeardKey => !string.IsNullOrWhiteSpace(id) ? id.Trim() : source != null ? source : this;

    // a HeardKey as text, for saves; null for one with neither an id nor a name
    public static string KeyText(object key) => key is Conversation asset ? (asset != null && asset.name != "" ? asset.name : null) : key as string;

    public static List<object> KeysOf(List<string> texts)
    {
        var keys = Resources.FindObjectsOfTypeAll<Conversation>().Select(c => c.HeardKey).Distinct().ToList();
        return texts.Select(text => keys.Find(key => KeyText(key) == text)).Where(key => key != null).ToList();
    }

    [NonSerialized] private int m_LineCount = -1;

    // + copies the last line, step included, so a copy added at the end gets the next step instead.
    // Lines that aren't copies (added from a file or a merge) keep their own step.
    private void OnValidate()
    {
        if (m_LineCount >= 0)
        {
            for (int i = Mathf.Max(m_LineCount, 1); i < lines.Count; i++)
            {
                ConversationLine line = lines[i];
                ConversationLine previous = lines[i - 1];
                if (line.text != previous.text || line.step != previous.step) continue;
                line.step = previous.step + 1;
                lines[i] = line;
            }
        }
        m_LineCount = lines.Count;
    }
}



[CreateAssetMenu(menuName = "Game/MultiNpcConversation")]
public class MultiNpcConversation : ScriptableObject
{
    public List<Conversation> multiLines = new();
}