using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;

public class ConversationRunner : MonoBehaviour, IRewindable
{
    [SerializeField] SpeechBubble bubblePrefab;
    public SpeechBubble BubblePrefab => bubblePrefab;
    [SerializeField] float listenRadius = 3f;
    [Tooltip("Conversation bubbles next to the prefab's size, which idle chatter keeps.")]
    [SerializeField] float dialogueScale = 1.5f;
    [Tooltip("How long a shiny (CanReply) bubble waits for a song before the conversation goes on. The song menu stops it.")]
    [SerializeField] float replySeconds = 8f;
    [Tooltip("On: a song sung on a CanReply bubble is sung to everyone in the conversation, and works if any of them reacts to it with an On Song. Off: only to the NPC whose bubble it is.")]
    [SerializeField] bool jointListening = true;
    [Tooltip("Prefab with a KeyPrompt on its root. The root sits on top of the bubble or head, so build the icon above it. Empty: a plain Q in text.")]
    [SerializeField] KeyPrompt qPrompt;
    [Tooltip("Same as Q Prompt, for E. Empty: a plain E in text.")]
    [SerializeField] KeyPrompt ePrompt;
    [Tooltip("Space between a bubble or head and the key prompt above it.")]
    [SerializeField] float promptGap = 0.2f;
    [SerializeField] float promptSize = 4f;
    [SerializeField] Color promptColor = new(1f, 0.95f, 0.6f);

    [Tooltip("What the player took from song and journal bubbles. Rewinds and reset cycles keep it.")]
    public PlayerProgress progress = new();
    [Tooltip("Song, journal and CanReply bubbles the player saw, while their host's schedule entry lasts.")]
    public PlayerState state = new() { caughtResetSeconds = 4f };
    private SeenBubble seenIn; // the conversation playing: its host, the host's rule and the cycle

    private readonly HashSet<object> heard = new(); // Conversation.HeardKey: every NPC's copy of a conversation counts

    // the conversation being listened to and where it is, as fields a rewind can put back (see TalkState)
    private Conversation listeningTo; // null: not listening
    private List<NpcSchedule> speakers, hidden;
    private List<ConversationLine> lines; // what StartConversation kept, never edited after
    private int step, next;               // first line of the step showing, and of the next one
    private List<Turn> turns = new();
    private List<int> shown = new();      // lines up and not taken, as positions in lines
    private float stepStart;              // on Rewind.Now, like every line timer here: the song menu stops it
    private bool took;                    // a song or journal bubble was taken in this step
    private ConversationLine? reply;      // the CanReply line the song menu is open for
    private bool lineShown;               // one line sound per frame, however many speakers show a line
    private List<(string sound, float delay)> startSounds; // the conversation's, by delay, played as they come due
    private int soundsPlayed;
    private float startedAt;              // on Rewind.Now
    private Transform soundsAt;           // its host
    private HashSet<Role> spoke = new(), lastSpoke = new(); // this frame's and the latest lines' speakers: a grunt each until someone else talks
    private readonly Dictionary<Transform, SpeechBubble> bubbles = new();
    private readonly Dictionary<SpeechBubble, float> bubbleShownAt = new(); // which line each bubble shows, by when it began
    private readonly Track<TalkState> m_Talks = new();
    private TalkState m_Restored;
    private bool m_HasRestored;

    private bool absorbPressed;
    private bool interactPressed;
    private bool spacePressed;
    private SongMenu menu;
    private KeyPrompt listenPrompt;
    private readonly Dictionary<Transform, KeyPrompt> absorbPrompts = new();
    private readonly Dictionary<Transform, KeyPrompt> replyPrompts = new();

    void Awake()
    {
        menu = GetComponent<SongMenu>();
        listenPrompt = KeyPrompt.Create(qPrompt, "Q", promptSize, promptColor);
        state.landedAt = float.NegativeInfinity;
    }

    // ponytail: scans every NPC each frame, fine for a few dozen
    void LateUpdate()
    {
        state = state.Forget(IsStale);
        if (Listening)
        {
            bool rewinding = CharacterTime.World == TimeState.Rewinding;
            if (!rewinding) PlayStartSounds();
            if (!rewinding) Tick();
            if (lineShown) Sfx.Play(PlayerSounds.Get.convNextLine, transform.position);
            lineShown = false;
            GreetNewSpeakers();
            if (Listening) // the tick may have ended it
            {
                ShowBubbles();
                if (rewinding || reply != null) HidePrompts();
                else ShowPrompts(DevilSpeaks);
            }
        }
        bool free = !Listening && CharacterTime.World == TimeState.Running;
        var closest = free && !TryStartTriggered() && !TryAutoStart() ? Nearby().Find(npc => ConversationOf(npc) != null) : null;
        if (closest == null)
        {
            listenPrompt.Hide();
            return;
        }
        // Above the NPC's idle chatter bubble while it shows one, so the Q doesn't cover it.
        var chatter = closest.TryGetComponent<AutomaticChatter>(out var talk) ? talk.Bubble : null;
        if (chatter != null) listenPrompt.ShowAbove(chatter, promptGap);
        else listenPrompt.Show(bubblePrefab.HeadOf(closest.transform) + Vector3.up * promptGap);
    }

    public bool Listening => listeningTo != null;
    public float ListenRadius => listenRadius;

    public void OnListenAbsorb(InputValue value)
    {
        if (!value.isPressed) return;
        if (Listening) absorbPressed = true;
        else if (CharacterTime.World == TimeState.Running) TryStartListening();
    }

    // While listening, E absorbs like Q (or skips a Devil line set to Open Inventory), or opens the song menu on a CanReply line.
    public void OnInteract(InputValue value)
    {
        if (value.isPressed && Listening) interactPressed = true;
    }

    public void OnAdvance(InputValue value)
    {
        if (value.isPressed && Listening) spacePressed = true;
    }

    public List<NpcSchedule> Nearby()
    {
        var nearby = new List<NpcSchedule>();
        foreach (var npc in FindObjectsByType<NpcSchedule>(FindObjectsSortMode.None))
            if (Distance(npc) <= listenRadius) nearby.Add(npc);
        nearby.Sort((a, b) => Distance(a).CompareTo(Distance(b)));
        return nearby;
    }

    public bool CanListen() => Nearby().Exists(npc => ConversationOf(npc) != null);

    private float Distance(NpcSchedule npc) => Vector3.Distance(npc.transform.position, transform.position);

    private void TryStartListening()
    {
        var closest = Nearby().Find(npc => ConversationOf(npc) != null);
        if (closest != null) StartConversation(ConversationOf(closest), closest);
    }

    // As if the player had pressed Q on host: time pauses, the conversation's speakers join, and once it ends it counts as
    // heard (One Shot, Set nodes waiting on it). False if a conversation is already running or time isn't running.
    // also while a reset is on its way, e.g. a chapter 3 hint the old day's facts set off as chapter 2 ends
    public bool StartConversation(Conversation conversation, NpcSchedule host)
    {
        if (conversation == null || host == null || Listening || CharacterTime.World != TimeState.Running
            || NpcWorld.Instance.ResetPending) return false;
        speakers = SpeakersOf(conversation, host);
        foreach (var npc in speakers)
            if (npc.TryGetComponent(out InternalState talking)) talking.BeginInteraction();
        string routine = host.TryGetComponent(out InternalState hostState) ? hostState.data.routine : null;
        seenIn = new SeenBubble { host = host.role, routine = routine, cycle = NpcWorld.Instance.Cycle };
        bool firstTime = heard.Add(conversation.HeardKey);
        lines = new List<ConversationLine>();
        foreach (var line in conversation.lines)
        {
            if (!firstTime && !conversation.triggered && IsDevil(line)) continue;
            if (!IsDevil(line) && line.skippableWithAction != SkipAction.DefaultSkip)
                Debug.LogWarning($"\"{line.text}\" in {conversation.name}: Skippable With Action only works on Devil lines, so it's skipped as usual.", conversation);
            if (line.Applies) lines.Add(TurnOffIfAnswered(TurnOffIfTaken(line), speakers));
            else NpcWorld.Trace($"Skips \"{line.text}\": the When around its Say doesn't hold");
        }
        hidden = speakers.FindAll(npc => !npc.gameObject.activeSelf);
        SetMuted(speakers, true);
        listeningTo = conversation;
        spoke.Clear();
        lastSpoke.Clear();
        next = 0;
        NextStep();
        Sfx.Play(PlayerSounds.Get.convStart, transform.position);
        startSounds = new List<(string sound, float delay)>(conversation.startSounds);
        startSounds.Sort((a, b) => a.delay.CompareTo(b.delay));
        (soundsPlayed, startedAt, soundsAt) = (0, Rewind.Now, host.transform);
        return true;
    }

    // its Play Sound nodes on start, each once its delay has gone by on the history clock (stopped in the song menu)
    private void PlayStartSounds()
    {
        for (; startSounds != null && soundsPlayed < startSounds.Count && Rewind.Now - startedAt >= startSounds[soundsPlayed].delay; soundsPlayed++)
            Sfx.Play(startSounds[soundsPlayed].sound, soundsAt.position);
    }

    // Until it's heard, a conversation set to Auto Starts starts by itself once its NPC is ready to interact and on screen,
    // or anywhere when all its lines show over the player.
    private bool TryAutoStart()
    {
        foreach (var npc in FindObjectsByType<NpcSchedule>(FindObjectsInactive.Exclude))
        {
            var conversation = ConversationOf(npc);
            if (conversation == null || !conversation.autoStarts || NpcWorld.Instance.HasHeard(conversation)) continue;
            if (!OverPlayer(conversation) && !AutomaticChatter.OnScreen(npc.transform.position)) continue;
            NpcWorld.Trace($"{npc.role} starts \"{NpcWorld.Label(conversation)}\" by itself");
            return StartConversation(conversation, npc);
        }
        return false;
    }

    // A conversation under On Player whose trigger fired, in graph order. One whose NPC must be on screen and isn't waits.
    private bool TryStartTriggered()
    {
        foreach (TriggeredConversation triggered in NpcWorld.Instance.Triggered)
        {
            if (!triggered.queued) continue;
            Conversation conversation = triggered.conversation;
            if (conversation.oneShot && NpcWorld.Instance.HasHeard(conversation))
            {
                triggered.queued = false;
                continue;
            }
            if (AdvancingClock.Instance.Seconds < triggered.queuedAt + conversation.waitSeconds) continue;
            if (!NpcWorld.Instance.TryGetNpc(triggered.owner, out InternalState npc) || !npc.TryGetComponent(out NpcSchedule host)) continue;
            if (!OverPlayer(conversation) && !AutomaticChatter.OnScreen(host.transform.position)) continue;
            // refused while a reset is on its way: it stays queued, so the new cycle can start it
            if (!StartConversation(conversation, host)) return false;
            triggered.queued = false;
            NpcWorld.Trace($"{triggered.owner} starts \"{NpcWorld.Label(conversation)}\": its On Player fired");
            return true;
        }
        return false;
    }

    // Devil lines with no Above show over the player (see AnchorOf), wherever their NPC is.
    private static bool OverPlayer(Conversation conversation) =>
        conversation.lines.Count > 0 && conversation.lines.TrueForAll(line => line.speaker == Role.Devil && line.above == Role.Default);

    private List<NpcSchedule> SpeakersOf(Conversation conversation, NpcSchedule host)
    {
        var speakers = new List<NpcSchedule>();
        foreach (var npc in FindObjectsByType<NpcSchedule>(FindObjectsInactive.Exclude))
        {
            // Say Multi lines name their speaker's role, so those NPCs join even with a different conversation of their own.
            bool speaks = ConversationOf(npc) == conversation
                || conversation.lines.Exists(line => line.speaker == npc.role || (line.above != Role.Default && line.above == npc.role));
            if (!speaks) continue;
            // The Devil follows the player, not the conversation, so it joins from anywhere.
            if (npc.role == Role.Devil || Vector3.Distance(npc.transform.position, host.transform.position) <= NpcWorld.MeetingRadius) speakers.Add(npc);
        }
        return speakers;
    }

    private static Conversation ConversationOf(NpcSchedule npc)
    {
        // The entry first: picking it can move the NPC to another entry, which it isn't ready for yet.
        if (!npc.TryGetEntry(npc.GetCurrentHour(), out var entry) || entry.conversation == null) return null;
        if (npc.TryGetComponent<InternalState>(out var state) && state.data.interactState != InteractState.ReadyToInteract) return null;
        Conversation conversation = entry.conversation;
        if (conversation.oneShot && NpcWorld.Instance.HasHeard(conversation)) return null;
        if (!SpeakersInPlace(conversation, npc)) return null;
        return conversation.requirements == null || NpcWorld.Instance.Holds(npc.role, conversation.requirements) ? conversation : null;
    }

    // A host that arrives first is ready while the others still walk, and Q would start the conversation without them.
    private static bool SpeakersInPlace(Conversation conversation, NpcSchedule host)
    {
        foreach (Role role in NpcWorld.OtherSpeakers(conversation, host.role))
        {
            if (!NpcWorld.Instance.TryGetNpc(role, out InternalState other) || other == null) continue;
            if (other.data.interactState != InteractState.ReadyToInteract) return false;
            if (Vector3.Distance(other.transform.position, host.transform.position) > NpcWorld.MeetingRadius) return false;
        }
        return true;
    }

    // The next run of lines with the same step; false once the conversation is over.
    private bool NextStep()
    {
        if (next >= lines.Count)
        {
            End();
            return false;
        }
        step = next;
        turns = TurnsFrom(step, out next);
        shown = new List<int>();
        took = false;
        stepStart = Rewind.Now;
        absorbPressed = interactPressed = spacePressed = false;
        ApplyTime();
        return true;
    }

    // A speaker with several lines in this step says them in turn in its bubble; the others' bubbles stay up meanwhile.
    private List<Turn> TurnsFrom(int first, out int after)
    {
        var made = new List<Turn>();
        int i = first;
        do
        {
            var anchor = AnchorOf(lines[i], speakers);
            var turn = made.Find(t => t.anchor == anchor);
            if (turn == null) made.Add(turn = new Turn { anchor = anchor });
            turn.lines.Add(lines[i]);
            turn.at.Add(i);
        } while (++i < lines.Count && lines[i].step == lines[first].step);
        after = i;
        return made;
    }

    private bool DevilSpeaks => turns.Exists(t => t.lines.Exists(IsDevil));

    // Time stands still while listening, and a Devil line freezes everyone but the Devil. Also after a rewind lands in a
    // conversation; false when not listening.
    public bool ApplyTime()
    {
        if (!Listening) return false;
        CharacterTime.SetState(TimeState.Paused);
        if (!DevilSpeaks) return true;
        var devils = new List<CharacterTime>();
        foreach (var turn in turns)
            if (turn.lines.Exists(IsDevil) && turn.anchor.TryGetComponent<CharacterTime>(out var devilTime) && !devils.Contains(devilTime))
                devils.Add(devilTime);
        if (NpcWorld.Instance.TryGetNpc(Role.Devil, out var devil) && devil.TryGetComponent<CharacterTime>(out var npcTime))
            devils.Add(npcTime);
        CharacterTime.SetState(TimeState.Frozen, devils.ToArray());
        return true;
    }

    private void End()
    {
        Conversation finished = listeningTo;
        foreach (Role role in lastSpoke) VoiceOf(role)?.Farewell();
        Leave();
        foreach (var npc in speakers)
            if (npc.TryGetComponent(out InternalState talking)) talking.EndInteraction();
        CharacterTime.SetState(TimeState.Running);
        NpcWorld.Instance.ConversationFinished(finished);
    }

    // Drops the conversation being listened to without counting it as heard, e.g. when the cycle is about to reset under it.
    public void Abandon()
    {
        if (!Listening) return;
        Leave();
        foreach (var npc in speakers)
            if (npc.TryGetComponent(out InternalState talking)) talking.EndInteraction();
        CharacterTime.SetState(TimeState.Running);
    }

    // the bubbles and prompts go and the speakers chatter again; also when a rewind lands before the conversation
    private void Leave()
    {
        HidePrompts();
        foreach (var bubble in bubbles.Values) Destroy(bubble.gameObject);
        bubbles.Clear();
        bubbleShownAt.Clear();
        foreach (var npc in hidden) npc.gameObject.SetActive(false);
        SetMuted(speakers, false);
        listeningTo = null;
        turns = new List<Turn>();
        reply = null;
    }

    // What the Play loop did each frame: Space, the line timers, Q and E move the step on; a finished step starts the next.
    private void Tick()
    {
        if (reply != null)
        {
            if (menu.IsOpen) return; // the history clock stops meanwhile, so the step's timers wait too
            ConversationLine answered = reply.Value;
            reply = null;
            if (menu.Sang && NpcWorld.Instance.TryGetNpc(answered.speaker, out InternalState answeredBy))
                answeredBy.data = answeredBy.data.Answered(answered.text);
            absorbPressed = interactPressed = spacePressed = false;
            // a wrong song moves it on too, without answering the bubble: the listeners' replies to it, held while they
            // talk, are said once the conversation ends
            if ((menu.Sang || menu.SangWrong) && !Advance()) NextStep();
            return;
        }
        float now = Rewind.Now;
        bool devilSpeaks = DevilSpeaks;
        bool holds = devilSpeaks; // a CanReply line waits Reply Seconds for the song, then the conversation goes on
        // Space advances any step, except past a Devil line that asks for another action or past a song or journal bubble.
        if (spacePressed)
        {
            spacePressed = false;
            bool blocked = devilSpeaks ? DevilAsksAction(turns) : ShownAbsorbable;
            if (!blocked && !Advance())
            {
                NextStep();
                return;
            }
        }
        // Other steps move on by themselves: each line stays up for its seconds (Seconds Speaking when 0).
        foreach (var turn in turns)
        {
            if (turn.Waiting ? now - stepStart >= turn.lines[0].delaySeconds
                : !holds && turn.HasMore && now - turn.shownAt >= LineSeconds(turn.Current))
                ShowNext(turn);
        }
        if (!holds && turns.TrueForAll(t => !t.Waiting && !t.HasMore && now - t.shownAt >= LineSeconds(t.Current)))
        {
            NextStep();
            return;
        }

        // Q (or E) on a step with a song or journal bubble takes it and advances like Space; once taken, it keeps
        // advancing that step. In a step with a Devil line, only the showing Devil line decides: Absorb Bubble lets Q
        // do this, Open Inventory lets E skip it (opening the menu on a CanReply line), and On Select Song waits for the song.
        var replyTo = ReplyTurn(turns);
        if (interactPressed && replyTo != null && CanReply(turns, devilSpeaks) && replyTo.anchor.TryGetComponent<NpcSchedule>(out var listener))
        {
            reply = replyTo.Current;
            if (DevilAllows(turns, SkipAction.OpenInventory)) Advance();
            HidePrompts();
            var devilTurn = turns.Find(t => !t.Waiting && IsDevil(t.Current));
            menu.Open(ListenersOf(listener, speakers), devilTurn?.Current.text);
            return;
        }

        bool absorb = devilSpeaks
            ? absorbPressed && DevilAllows(turns, SkipAction.AbsorbBubble)
            : (absorbPressed || interactPressed) && (took || ShownAbsorbable);
        if (absorb)
        {
            var taking = shown.FindAll(i => IsAbsorbable(lines[i]));
            taking.ForEach(i => Collect(lines[i]));
            if (taking.Exists(i => lines[i].type == BubbleType.Song)) Sfx.Play(PlayerSounds.Get.absorbPerformance, transform.position);
            if (taking.Exists(i => lines[i].type == BubbleType.Journal)) Sfx.Play(PlayerSounds.Get.absorbJournal, transform.position);
            shown.RemoveAll(i => IsAbsorbable(lines[i]));
            took |= taking.Count > 0;
            if (!Advance())
            {
                NextStep();
                return;
            }
        }
        else if (devilSpeaks && interactPressed && DevilAllows(turns, SkipAction.OpenInventory))
        {
            if (!Advance())
            {
                NextStep();
                return;
            }
        }
        absorbPressed = interactPressed = false;
    }

    private bool ShownAbsorbable => shown.Exists(i => IsAbsorbable(lines[i]));

    // One speaker's lines within a step, said in turn in its bubble.
    private sealed class Turn
    {
        public Transform anchor;
        public readonly List<ConversationLine> lines = new();
        public readonly List<int> at = new(); // the same lines, as positions in the conversation's lines
        public int index = -1; // -1: its first line is still waiting for its Delay Seconds
        public float shownAt;  // Rewind.Now

        public bool Waiting => index < 0;
        public bool HasMore => index >= 0 && index + 1 < lines.Count;
        public ConversationLine Current => lines[index];
    }

    // Open Inventory and On Select Song only hold the step while it has a CanReply bubble to sing to, and Absorb Bubble
    // while it has a song or journal bubble to take: once answered or taken, a replay shows it as a plain line, and Space
    // has to skip them.
    private static bool DevilAsksAction(List<Turn> turns)
    {
        bool canReply = ReplyTurn(turns) != null;
        bool canTake = turns.Exists(t => t.lines.Exists(IsAbsorbable));
        return turns.Exists(t => !t.Waiting && IsDevil(t.Current) && SkipOf(t.Current) switch
        {
            SkipAction.DefaultSkip => false,
            SkipAction.AbsorbBubble => canTake,
            SkipAction.OpenInventory or SkipAction.OnSelectSong => canReply,
            _ => true,
        });
    }

    private static bool DevilAllows(List<Turn> turns, SkipAction action) =>
        turns.Exists(t => !t.Waiting && IsDevil(t.Current) && SkipOf(t.Current) == action);

    // Shows lines still waiting for their delay, else the next line of each speaker that has more. False when nothing is left.
    // a line still waiting for its Delay Seconds isn't skipped: the step stays until it shows
    private bool Advance()
    {
        var ready = turns.FindAll(t => !t.Waiting && t.HasMore);
        ready.ForEach(ShowNext);
        return ready.Count > 0 || turns.Exists(t => t.Waiting);
    }

    private void ShowNext(Turn turn)
    {
        turn.index++;
        shown.Add(turn.at[turn.index]);
        turn.shownAt = Rewind.Now;
        lineShown |= step > 0 || turn.index > 0; // the first lines come with Conv Start
        spoke.Add(turn.Current.speaker);
        if (!IsAbsorbable(turn.Current) && turn.Current.type != BubbleType.CanReply) return;
        SeenBubble seen = seenIn;
        seen.type = turn.Current.type;
        seen.speaker = turn.Current.speaker;
        seen.key = PlayerProgress.KeyOf(turn.Current);
        state = state.Saw(seen);
    }

    private void GreetNewSpeakers()
    {
        if (spoke.Count == 0) return;
        foreach (Role role in spoke)
            if (!lastSpoke.Contains(role)) VoiceOf(role)?.Greet();
        (lastSpoke, spoke) = (spoke, lastSpoke);
        spoke.Clear();
    }

    private CharacterVoice VoiceOf(Role role) => CharacterVoice.Of(speakers.Find(npc => npc.role == role));

    private float LineSeconds(ConversationLine line) =>
        line.type == BubbleType.CanReply ? replySeconds : line.seconds > 0f ? line.seconds : listeningTo.secondsSpeaking;

    // Each speaker's showing line, typed out for its age on the history clock, so a rewind takes the letters away. Its bar
    // fills over the line's seconds; a Devil step waits for the player, so it has none. Hidden while the jester sings,
    // since the history clock stops then and a new line would sit there empty.
    private void ShowBubbles()
    {
        if (menu.Singing)
        {
            foreach (var bubble in bubbles.Values) bubble.gameObject.SetActive(false);
            return;
        }
        bool devilSpeaks = DevilSpeaks;
        foreach (var (anchor, bubble) in bubbles)
            if (!turns.Exists(t => t.anchor == anchor && !t.Waiting)) bubble.gameObject.SetActive(false);
        foreach (var turn in turns)
        {
            if (turn.Waiting) continue;
            if (!turn.anchor.gameObject.activeSelf) turn.anchor.gameObject.SetActive(true);
            if (!bubbles.TryGetValue(turn.anchor, out var bubble))
            {
                bubbles[turn.anchor] = bubble = Instantiate(bubblePrefab);
                bubble.Grow(dialogueScale);
            }
            bubble.gameObject.SetActive(true);
            // by when its line began, which a rewind keeps, so putting the step back doesn't type the line again
            if (!bubbleShownAt.TryGetValue(bubble, out float at) || at != turn.shownAt)
            {
                bubble.Show(turn.Current, revealed: true);
                bubbleShownAt[bubble] = turn.shownAt;
            }
            float age = Rewind.Now - turn.shownAt;
            bubble.Reveal(age);
            bubble.SetTimer(devilSpeaks ? -1f : age / LineSeconds(turn.Current));
            bubble.PlaceAbove(turn.anchor);
        }
    }

    private static void SetMuted(List<NpcSchedule> npcs, bool muted)
    {
        foreach (var npc in npcs)
            if (npc.TryGetComponent<AutomaticChatter>(out var chatter)) chatter.Muted = muted;
    }

    // The one whose CanReply bubble it is, then with Joint Listening everyone else in the conversation.
    private List<NpcSchedule> ListenersOf(NpcSchedule replying, List<NpcSchedule> speakers)
    {
        var listeners = new List<NpcSchedule> { replying };
        if (jointListening) listeners.AddRange(speakers.FindAll(npc => npc != replying));
        return listeners;
    }

    private static Turn ReplyTurn(List<Turn> turns) =>
        turns.Find(t => !t.Waiting && t.Current.type == BubbleType.CanReply && t.anchor.TryGetComponent<NpcSchedule>(out _));

    private static bool CanReply(List<Turn> turns, bool devilSpeaks) =>
        !devilSpeaks || DevilAllows(turns, SkipAction.OpenInventory) || DevilAllows(turns, SkipAction.OnSelectSong);

    // Q above each song or journal bubble while Q would take it, E above the CanReply bubble while E would open the menu.
    private void ShowPrompts(bool devilSpeaks)
    {
        bool canAbsorb = devilSpeaks ? DevilAllows(turns, SkipAction.AbsorbBubble) : ShownAbsorbable;
        var replyTo = CanReply(turns, devilSpeaks) ? ReplyTurn(turns) : null;
        Place(absorbPrompts, qPrompt, "Q", canAbsorb ? turns.FindAll(t => !t.Waiting && IsAbsorbable(t.Current)).ConvertAll(t => t.anchor) : new List<Transform>());
        Place(replyPrompts, ePrompt, "E", replyTo != null ? new List<Transform> { replyTo.anchor } : new List<Transform>());
    }

    private void HidePrompts()
    {
        Place(absorbPrompts, qPrompt, "Q", new List<Transform>());
        Place(replyPrompts, ePrompt, "E", new List<Transform>());
    }

    private void Place(Dictionary<Transform, KeyPrompt> prompts, KeyPrompt prefab, string key, List<Transform> above)
    {
        foreach (var anchor in above)
            if (!prompts.ContainsKey(anchor)) prompts[anchor] = KeyPrompt.Create(prefab, key, promptSize, promptColor);
        foreach (var (anchor, prompt) in prompts)
        {
            if (!above.Contains(anchor))
            {
                prompt.Hide();
                continue;
            }
            prompt.ShowAbove(bubbles[anchor], promptGap);
        }
    }

    // A CanReply line already answered with the right song shows as a plain line when heard again.
    // so does one of an NPC with rules when every song its listeners react to was already sung or banned
    private ConversationLine TurnOffIfAnswered(ConversationLine line, List<NpcSchedule> speakers)
    {
        if (line.type != BubbleType.CanReply) return line;
        bool answered = NpcWorld.Instance.TryGetNpc(line.speaker, out InternalState npc) && npc.data.HasAnswered(line.text);
        NpcSchedule replying = speakers.Find(s => s.role == line.speaker);
        bool songLeft = replying == null || !replying.followsRules
            || NpcWorld.Instance.CanStillReply(ListenersOf(replying, speakers).ConvertAll(s => s.role));
        if (!answered && songLeft) return line;
        if (!answered) NpcWorld.Trace($"\"{line.text}\" isn't CanReply: every song its listeners react to was already sung or banned");
        line.type = BubbleType.Basic;
        return line;
    }

    // a reset cycle forgets the last fall and refills coherence. devil: its lines show again as if new. journal: taken
    // bubbles are song and journal bubbles again
    public void NewCycle(bool devil, bool journal)
    {
        state.landedAt = float.NegativeInfinity;
        if (menu != null) state.coherence = menu.StartCoherence;
        if (devil) heard.Clear();
        if (journal) progress = new PlayerProgress();
    }

    public void SaveTo(SaveData save)
    {
        save.journal = new List<JournalEntry>(progress.journal);
        save.songs = progress.songs.ConvertAll(song => song.Id);
        save.songsFrom = new List<Role>(progress.songsFrom);
        save.devilHeard = heard.Select(Conversation.KeyText).Where(text => text != null).ToList();
    }

    // songs by id among the loaded ones: every song the player can take is in the scene
    public void LoadFrom(SaveData save)
    {
        Song[] songs = Resources.FindObjectsOfTypeAll<Song>();
        progress = new PlayerProgress { journal = new List<JournalEntry>(save.journal) };
        for (int i = 0; i < save.songs.Count; i++)
        {
            Song song = Array.Find(songs, known => known.Id == save.songs[i]);
            if (song != null) progress.Give(song, i < save.songsFrom.Count ? save.songsFrom[i] : Role.Default);
        }
        heard.UnionWith(Conversation.KeysOf(save.devilHeard));
    }

    // A song or journal bubble already taken shows as a plain line. A hard reset will clear progress, so it's back.
    private ConversationLine TurnOffIfTaken(ConversationLine line)
    {
        if (IsAbsorbable(line) && progress.Has(line)) line.type = BubbleType.Basic;
        return line;
    }

    // Song and journal bubbles seen but not taken, or (replies) CanReply bubbles seen but not answered.
    public int Missed(bool replies) => state.seen == null ? 0 : state.seen.FindAll(seen => replies
        ? seen.type == BubbleType.CanReply && !(NpcWorld.Instance.TryGetNpc(seen.speaker, out InternalState npc) && npc.data.HasAnswered(seen.key))
        : seen.type != BubbleType.CanReply && !progress.Has(seen.type, seen.key)).Count;

    // A seen bubble is forgotten once its host's schedule entry is over: it can't be found again.
    private static bool IsStale(SeenBubble seen)
    {
        if (seen.cycle != NpcWorld.Instance.Cycle) return true; // a reset cycle forgets everything seen
        // An NPC without rules keeps an empty routine, so it lasts the cycle, and so does one without an InternalState.
        return NpcWorld.Instance.TryGetNpc(seen.host, out InternalState npc) && npc.data.routine != seen.routine;
    }

    private static bool IsAbsorbable(ConversationLine line) => line.type is BubbleType.Journal or BubbleType.Song;

    // said by the Devil, or shown as the Devil's bubble: it holds the step and is skipped with its action
    private static bool IsDevil(ConversationLine line) => line.IsDevil;

    // a devil journal or song bubble left at Default Skip is taken with Q, so Space can't skip it uncollected
    private static SkipAction SkipOf(ConversationLine line) =>
        line.skippableWithAction == SkipAction.DefaultSkip && IsAbsorbable(line) ? SkipAction.AbsorbBubble : line.skippableWithAction;

    private Transform AnchorOf(ConversationLine line, List<NpcSchedule> speakers)
    {
        bool devil = line.speaker == Role.Devil;
        if (devil && line.above == Role.Default) return transform;
        var who = devil ? line.above : line.speaker;
        var speaker = speakers.Find(s => s.role == who);
        if (speaker != null) return speaker.transform;
        Debug.LogWarning($"No nearby NPC with role {who} for line \"{line.text}\"");
        return transform;
    }

    private void Collect(ConversationLine line)
    {
        if (line.type == BubbleType.Song && line.song == null) Debug.LogWarning($"Song line \"{line.text}\" has no Song asset assigned");
        else progress.Take(line);
    }

    // rewind: the conversation at one time. Its turns are rebuilt from step, then given their line and when it began.
    private struct TalkState : IEquatable<TalkState>
    {
        public Conversation conversation; // null: not listening
        public List<NpcSchedule> speakers, hidden;
        public List<ConversationLine> lines;
        public SeenBubble seenIn;
        public int step;
        public float stepStart;
        public bool took;
        public List<int> said;      // per turn, its line showing; -1 still waiting
        public List<float> shownAt; // per turn
        public List<int> shown;

        public bool Equals(TalkState o) => conversation == o.conversation && lines == o.lines && step == o.step
            && stepStart == o.stepStart && took == o.took
            && (conversation == null || said.SequenceEqual(o.said) && shownAt.SequenceEqual(o.shownAt) && shown.SequenceEqual(o.shown));
    }

    // copies of what changes, so play after a rewind never changes the history
    public void Record(float time) => m_Talks.Record(time, !Listening ? default : new TalkState
    {
        conversation = listeningTo, speakers = speakers, hidden = hidden, lines = lines, seenIn = seenIn, step = step,
        stepStart = stepStart, took = took, said = turns.ConvertAll(t => t.index), shownAt = turns.ConvertAll(t => t.shownAt),
        shown = new List<int>(shown),
    });

    public void Restore(float time)
    {
        if (m_Talks.Empty) return;
        TalkState s = m_Talks.At(time);
        if (m_HasRestored && s.Equals(m_Restored)) return;
        m_Restored = s;
        m_HasRestored = true;
        if (Listening && (s.conversation != listeningTo || s.lines != lines)) Leave();
        if (s.conversation == null) return;
        listeningTo = s.conversation;
        speakers = s.speakers;
        hidden = s.hidden;
        lines = s.lines;
        seenIn = s.seenIn;
        step = s.step;
        turns = TurnsFrom(step, out next);
        for (int i = 0; i < turns.Count; i++)
        {
            turns[i].index = s.said[i];
            turns[i].shownAt = s.shownAt[i];
        }
        stepStart = s.stepStart;
        took = s.took;
        shown = new List<int>(s.shown);
        reply = null;
        spoke.Clear();
        lastSpoke = turns.FindAll(t => !t.Waiting).Select(t => t.Current.speaker).ToHashSet(); // so landing here doesn't grunt again
        SetMuted(speakers, true);
    }

    public void Cut(float time)
    {
        m_Talks.Cut(time);
        m_HasRestored = false;
    }
}
