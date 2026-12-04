using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Unity.Behavior;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using static RuleGraphBuilder;

// Builds the story's rule graphs, one per character, into Assets/RuleGraphs/Story: the court's schedules and talks
// (Court), the Devil's chapter scenes, hints and the Red Baron intro (Devil). Tools > Rules > Set Up Story Scene puts
// each graph on its character. The design is in the "King Logic Pass" sheet, Implementation Plan tab.
//
// Dialogue and songs come from Assets/Data/Story/StoryLines.json (exported from the sheet's "Writing Script" tab). Lines are picked
// here by their script ID, so a text change only needs a new export and a rebuild. A line added after "CB06-Q3" with the
// id "CB06-Q3a" is picked up with it.
//
// State: the Devil's storyline is the chapter. Everything that changes within a day is a Fact on a character (a reset
// cycle clears it) or When Heard. The Devil's own Facts last through reset cycles. Rebuilding replaces any hand edits
// in the graph assets.
//
// A Set under a talk or a timer works once a day per Schedule Entry: an entry left before then gives up its Sets, even
// if the character comes back to it.
internal static partial class StoryGraphBuilder
{
    private const string k_Graphs = "Assets/RuleGraphs/Story";
    private const string k_Data = "Assets/Data/Story/StoryLines.json";
    private const string k_Facts = "Assets/Data/Facts";
    private const string k_Checks = "Assets/Data/PlayerChecks";
    private const string k_Win = "Assets/Data/ScriptedEvents/Win.asset";
    internal const string ScenePath = "Assets/Scenes/StoryComplexScene.unity";
    // on: songs already in the project get the json's title and lyrics again; off keeps hand edits (new ones are still made)
    private static readonly bool s_OverwriteSongs = false;
    // on: the Devil's tips and reminders wait s_TipsDelaySeconds once due, so the replies to the song or talk that set
    // them off are said first; off: they start at once
    private static readonly bool s_DelayDevilTips = false;
    private static readonly int s_TipsDelaySeconds = 7;

    private const Role King = Role.King, Queen = Role.Queen, Knight = Role.Knight, Princess = Role.Princess, Priest = Role.Priest,
        Commander = Role.Commander, Chancellor = Role.Chancellor, Treasurer = Role.Treasurer, Duchess = Role.Duchess,
        Inquisitor = Role.Inquisitor, Baron = Role.RedBaron, Devil = Role.Devil;

    // The characters with a graph of their own.
    internal static readonly Role[] Cast =
    {
        King, Queen, Knight, Princess, Priest, Commander, Chancellor, Treasurer, Duchess, Inquisitor, Baron, Devil,
    };

    internal static string GraphPath(Role role) => $"{k_Graphs}/Story_{role}.asset";

    // The scene's clock, set by Set Up Story Scene. The day is five phases of an hour: Phase 1 is 19-20, ... Phase 5 is
    // 23-24. The day is over at midnight (24), when it starts again.
    internal const int FirstHour = 19, LastHour = FirstHour + 5;
    internal const float SecondsPerHour = 60f;
    private const int P1 = FirstHour, P2 = P1 + 1, P3 = P1 + 2, P4 = P1 + 3, P5 = P1 + 4, End = LastHour;

    // ---------------------------------------------------------------- build

    [MenuItem("Tools/Rules/Rebuild Story Graph")]
    private static void Rebuild() => Build(extended: false);

    // extended: with StoryLinesExtended.json's lines and sequences on top (StoryBuilderExtended.cs)
    private static void Build(bool extended)
    {
        if (!Load() || extended && !LoadExtension()) return;
        s_Placed.Clear();
        s_Talks.Clear();
        Dictionary<Role, Spec> roots = Roots(extended);

        foreach (Role role in Cast)
        {
            BehaviorAuthoringGraph graph = RuleGraphBuilder.Rebuild(GraphPath(role), roots[role]);
            ScheduleEntryIdSync.Apply(graph);
            graph.SetAssetDirty();
            graph.BuildRuntimeGraph();
            AssetDatabase.SaveAssetIfDirty(graph);
        }

        CheckScene();
        string unused = string.Join(", ", s_Lines.Keys.Where(id => !s_Used.Contains(id)));
        Debug.Log($"[Story] Story graphs rebuilt{(extended ? " with " + k_Extension : "")} in {k_Graphs}: {Cast.Length} graphs, {s_Placed.Count} schedule entries, " +
                  $"{s_Talks.Count} talks, {s_Used.Count}/{s_Lines.Count} script lines used." +
                  (unused.Length > 0 ? $" Unused lines: {unused}" : ""));
    }

    // ---------------------------------------------------------------- data and assets

    [Serializable] private class Data { public List<Line> lines = new(); public List<SongText> songs = new(); }
    [Serializable] private class Line { public string id, speaker, text, bubble, delivery, reward, result, where, simultaneousWithId, skipWith; public int simultaneousIndex; public float seconds; }
    [Serializable] private class SongText { public string id, title, lyrics; }

    private static readonly Dictionary<string, Line> s_Lines = new();
    private static readonly List<string> s_Order = new();
    private static readonly HashSet<string> s_Used = new();
    private static readonly Dictionary<string, List<string>> s_After = new();    // extension lines, by the line they follow
    private static readonly Dictionary<string, List<string>> s_Appended = new(); // extension lines, by the conversation they end
    private static readonly Dictionary<string, Song> s_Songs = new(); // by title, as the script names them
    private static PlayerCheck s_Distance, s_Coherence, s_Missed, s_DayLeft;
    private static readonly Dictionary<Song, PlayerCheck> s_HasSong = new();
    private static NpcNavMeshSettings s_NavSettings;
    private static ScriptedEvent s_Win;

    private static Song Girlfriend, Approved, NoMoney, ChurchMoney, Forgiveness, KingKnows, OnYourSide;
    private static StorylineAsset[] Chapter; // 0 tutorial, 1 Clergy Blues, 2 Royal Affair, 3 Communist King, 4 won

    // On a character, cleared by every reset cycle; those on the Devil last through them.
    private static FactAsset AudienceStep, PitchDone, KingRests, SpeechGood, SpeechHeard, SawGoodSpeech, ConfessDue; // King
    private static FactAsset Confession, ToldOff, RestStep, DeathAnnounced, TrystDone; // Knight
    private static FactAsset WineStep, Distracted, ToPriest, BoastAnswered, CaughtStep; // Commander ([A] is Distracted)
    private static FactAsset Confessing, HoldBack, Confessed, SentHome;               // Queen ([C] is Confessed)
    private static FactAsset DanceCalled, SpeechCalled, SawSpeech, SawDeath;          // Queen
    private static FactAsset SawTellOff;                                              // Princess
    private static FactAsset WentIn, KingKilled, KingInRoom, GoesToKing;              // chapter 2's murder at the King's door
    private static FactAsset DanceStep;                                               // Red Baron, who calls the dance
    private static FactAsset BaronRevealed, IntroDone, PriestSolved, PlotKnown;       // Devil
    private static FactAsset Ambushed, TutorialStep;                                  // Devil

    private static bool Load()
    {
        s_Lines.Clear();
        s_Order.Clear();
        s_Used.Clear();
        s_Songs.Clear();
        s_After.Clear();
        s_Appended.Clear();
        if (!File.Exists(k_Data))
        {
            Debug.LogError($"[Story] No dialogue data at {k_Data}.");
            return false;
        }
        Data data = JsonUtility.FromJson<Data>(File.ReadAllText(k_Data));
        foreach (Line line in data.lines)
        {
            line.text = WithKeys(line.text);
            s_Lines[line.id] = line;
            s_Order.Add(line.id);
        }
        foreach (Line line in data.lines.Where(line => Linked(line) && !s_Lines.ContainsKey(line.simultaneousWithId)))
            Debug.LogError($"[Story] {line.id} is simultaneous with \"{line.simultaneousWithId}\", which the script doesn't have.");

        foreach (SongText text in data.songs)
        {
            Song song = SongAssets.FindOrCreate(text.id, text.title, text.lyrics);
            if (s_OverwriteSongs && (song.Lyrics != text.lyrics || song.InventoryTitle != text.title))
            {
                song.InventoryTitle = text.title;
                song.Lyrics = text.lyrics;
                EditorUtility.SetDirty(song);
            }
            s_Songs[text.title] = song;
        }
        bool songs = TrySong("Knight has a girlfriend", out Girlfriend) & TrySong("The King approved my project", out Approved)
                     & TrySong("The kingdom has no money", out NoMoney) & TrySong("The Church is Money", out ChurchMoney)
                     & TrySong("Forgiveness+", out Forgiveness) & TrySong("King knows and approves", out KingKnows)
                     & TrySong("He's on your side", out OnYourSide);
        if (!songs) return false;

        s_Distance = Check("Player Distance");
        s_Coherence = Check("Player Coherence");
        s_Missed = Check("Missed Bubbles");
        s_NavSettings = AssetFiles.Find<NpcNavMeshSettings>(_ => true);
        if (s_Distance == null || s_Coherence == null || s_Missed == null || s_NavSettings == null)
        {
            Debug.LogError($"[Story] Missing a Player Distance, Player Coherence or Missed Bubbles check in {k_Checks}, " +
                           "or an NPC Nav Mesh Settings asset.");
            return false;
        }
        s_HasSong.Clear();
        foreach (Song song in s_Songs.Values) s_HasSong[song] = HasSong(song);
        s_DayLeft = Check("Day Seconds Left") ?? CreateCheck<PlayerDaySecondsLeft>("Day Seconds Left");
        s_Win = AssetDatabase.LoadAssetAtPath<ScriptedEvent>(k_Win);
        if (s_Win == null)
        {
            Debug.LogError($"[Story] No Win scripted event at {k_Win}.");
            return false;
        }

        Chapter = new[] { "Story_Ch0_Tutorial", "Story_Ch1_ClergyBlues", "Story_Ch2_RoyalAffair", "Story_Ch3_CommunistKing", "Story_Ch4_Won" }
            .Select(StorylineAssets.FindOrCreate).ToArray();

        AudienceStep = Fact("Story_AudienceStep", FactType.Int);
        PitchDone = Fact("Story_PitchDone", FactType.Bool);
        KingRests = Fact("Story_KingRests", FactType.Bool);
        SpeechGood = Fact("Story_SpeechGood", FactType.Bool);
        Confession = Fact("Story_Confession", FactType.Int);
        ToldOff = Fact("Story_ToldOff", FactType.Bool);
        RestStep = Fact("Story_RestStep", FactType.Int);
        DeathAnnounced = Fact("Story_DeathAnnounced", FactType.Bool);
        BoastAnswered = Fact("Story_BoastAnswered", FactType.Bool);
        CaughtStep = Fact("Story_CaughtStep", FactType.Int);
        TrystDone = Fact("Story_TrystDone", FactType.Bool);
        WentIn = Fact("Story_InquisitorWentIn", FactType.Bool);
        KingInRoom = Fact("Story_KingInRoom", FactType.Bool);
        GoesToKing = Fact("Story_QueenGoesToKing", FactType.Bool);
        KingKilled = Fact("Story_KingKilled", FactType.Bool);
        ConfessDue = Fact("Story_ConfessDue", FactType.Bool);
        WineStep = Fact("Story_WineStep", FactType.Int);
        Distracted = Fact("Story_Distracted", FactType.Bool);
        ToPriest = Fact("Story_ToPriest", FactType.Bool);
        Confessing = Fact("Story_Confessing", FactType.Bool);
        HoldBack = Fact("Story_HoldBack", FactType.Bool);
        Confessed = Fact("Story_Confessed", FactType.Bool);
        SentHome = Fact("Story_SentHome", FactType.Bool);
        BaronRevealed = Fact("Story_BaronRevealed", FactType.Bool);
        IntroDone = Fact("Story_IntroDone", FactType.Bool);
        PriestSolved = Fact("Story_PriestSolved", FactType.Bool);
        PlotKnown = Fact("Story_PlotKnown", FactType.Bool);
        SpeechHeard = Fact("Story_SpeechHeard", FactType.Bool);
        SawGoodSpeech = Fact("Story_SawGoodSpeech", FactType.Bool);
        DanceCalled = Fact("Story_DanceCalled", FactType.Bool);
        SpeechCalled = Fact("Story_SpeechCalled", FactType.Bool);
        SawSpeech = Fact("Story_SawSpeech", FactType.Bool);
        SawDeath = Fact("Story_SawDeath", FactType.Bool);
        SawTellOff = Fact("Story_SawTellOff", FactType.Bool);
        DanceStep = Fact("Story_DanceStep", FactType.Int);
        Ambushed = Fact("Story_Ambushed", FactType.Bool);
        TutorialStep = Fact("Story_TutorialStep", FactType.Int);
        AssetDatabase.SaveAssets();
        return true;
    }

    private static PlayerCheck Check(string name) => AssetDatabase.LoadAssetAtPath<PlayerCheck>($"{k_Checks}/{name}.asset");

    private static PlayerCheck CreateCheck<T>(string name) where T : PlayerCheck
    {
        var check = ScriptableObject.CreateInstance<T>();
        AssetFiles.Create(check, k_Checks, name);
        return check;
    }

    // The check asset that says whether the player has taken this song, created if missing.
    private static PlayerCheck HasSong(Song song)
    {
        string name = $"Has Song {song.Id}";
        PlayerCheck check = Check(name);
        if (check != null) return check;
        check = ScriptableObject.CreateInstance<PlayerHasSong>();
        AssetFiles.Create(check, k_Checks, name);
        var serialized = new SerializedObject(check);
        serialized.FindProperty("song").objectReferenceValue = song;
        serialized.ApplyModifiedPropertiesWithoutUndo();
        return check;
    }

    private static bool TrySong(string title, out Song song)
    {
        if (s_Songs.TryGetValue(title, out song)) return true;
        Debug.LogError($"[Story] No song titled \"{title}\" in {k_Data}.");
        return false;
    }

    private static FactAsset Fact(string name, FactType type)
    {
        string path = $"{k_Facts}/{name}.asset";
        var fact = AssetDatabase.LoadAssetAtPath<FactAsset>(path);
        if (fact != null) return fact;
        fact = ScriptableObject.CreateInstance<FactAsset>();
        AssetFiles.Create(fact, k_Facts, name);
        var serialized = new SerializedObject(fact);
        serialized.FindProperty("type").enumValueIndex = (int)type;
        serialized.ApplyModifiedPropertiesWithoutUndo();
        return fact;
    }

    private static NavigationTargetAsset Spot(string id) => id == null ? null : NavigationTargetAssets.FindOrCreate(id);

    // ---------------------------------------------------------------- graph layout

    private sealed class Placed
    {
        public int From, To;
        public Role Role;
        public Spec Spec;
        public string Id, Destination;
    }

    private static readonly List<Placed> s_Placed = new();
    private static readonly List<(Role Host, int From, int To, string Destination, string Talk, Role[] Others)> s_Talks = new();
    private static readonly List<(int From, int To, Role Role, Spec Spec)> s_Rules = new(); // outside Schedule Entries

    // Each character's graph: its hour blocks, in the order the whole story first used those hours, then Execute
    // Schedule. Ties between equally specific entries go to the one added first, so more important entries are added
    // first. For Role keeps a graph put on the wrong character from doing anything.
    private static Dictionary<Role, Spec> Roots(bool extended)
    {
        s_Rules.Clear();
        Court();
        DevilStory();
        if (extended) ExtendedStory();

        var blocks = s_Placed.Select(p => (p.From, p.To, p.Role, p.Spec)).Concat(s_Rules)
            .GroupBy(item => (item.From, item.To)).ToList();
        foreach (Role extra in blocks.SelectMany(hours => hours.Select(item => item.Role)).Distinct().Except(Cast))
            Debug.LogError($"[Story] {extra} has rules but no graph: add it to Cast.");

        return Cast.ToDictionary(role => role, role =>
        {
            IEnumerable<Spec> own = blocks.Where(hours => hours.Any(item => item.Role == role && item.Spec != null))
                .Select(hours => Node<HourModifier>(Fields(("From", hours.Key.From), ("To", hours.Key.To)),
                    Node<ForRoleModifier>(Fields(("Role", role)),
                        hours.Where(item => item.Role == role && item.Spec != null).Select(item => item.Spec).ToArray())));
            return Node<SequenceComposite>(own.Append(Node<RepeaterModifier>(Node<ExecuteScheduleAction>(
                Fields(("UseNavmeshAgentRadiusToDetermineArrive", true), ("NavMeshSettings", s_NavSettings))))).ToArray());
        });
    }

    // ---------------------------------------------------------------- conditions

    private delegate Spec Condition(Spec child);

    private static Spec Under(IReadOnlyList<Condition> conditions, Spec spec)
    {
        for (int i = (conditions?.Count ?? 0) - 1; i >= 0; i--) spec = conditions[i](spec);
        return spec;
    }

    private static Condition[] If(params Condition[] conditions) => conditions;

    private static Condition FactIs(Role who, FactAsset fact, float value, NumberCompare compare = NumberCompare.Is) =>
        child => Node<WhenModifier>(Fields(("Who", who), ("Fact", fact), ("FactCompare", compare), ("FactValue", value)), child);

    private static Condition AtLeast(Role who, FactAsset fact, float value) => FactIs(who, fact, value, NumberCompare.AtLeast);
    private static Condition Yes(Role who, FactAsset fact) => FactIs(who, fact, 1f);
    private static Condition No(Role who, FactAsset fact) => FactIs(who, fact, 0f);

    private static Condition Heard(Role who, Song song, bool negate = false) => child =>
        Node<WhenHeardModifier>(Fields(("Who", who), ("Negate", negate), ("Song", song), ("Compare", NumberCompare.AtLeast), ("Times", 1)), child);

    private static Condition NotHeard(Role who, Song song) => Heard(who, song, true);

    private static Condition WhenPlayer(PlayerCheck check, NumberCompare compare, float value) => child =>
        Node<WhenPlayerModifier>(Fields(("Check", check), ("Compare", compare), ("Value", value)), child);

    // Whether the player is within these meters of a place, or at least that far from it.
    private static Condition Near(string spot, float meters) => child => Node<WhenPlayerModifier>(
        Fields(("Check", s_Distance), ("Compare", NumberCompare.Below), ("Value", meters), ("At", Spot(spot))), child);

    private static Condition Away(string spot, float meters) => child => Node<WhenPlayerModifier>(
        Fields(("Check", s_Distance), ("Compare", NumberCompare.AtLeast), ("Value", meters), ("At", Spot(spot))), child);

    // Whether the player has taken the song, on this day or any before it.
    private static Condition Has(Song song) => WhenPlayer(s_HasSong[song], NumberCompare.AtLeast, 1f);
    private static Condition Lacks(Song song) => WhenPlayer(s_HasSong[song], NumberCompare.Below, 1f);

    // the last seconds before midnight, when the Devil closes the day; time stands still while he talks, so he always finishes
    private const float ClosingSeconds = 4f;
    private static Condition Closing() => WhenPlayer(s_DayLeft, NumberCompare.Below, ClosingSeconds);

    // from this time of day on, e.g. From(20, 30) for half past eight
    private static Condition From(int hour, int minute) =>
        WhenPlayer(s_DayLeft, NumberCompare.Below, ((End - hour) * 60 - minute) * SecondsPerHour / 60f);

    private static Condition InChapter(int chapter) => child =>
        Node<WhenModifier>(Fields(("Who", Devil), ("StorylineIs", Chapter[chapter])), child);

    private static Condition NotChapter(int chapter) => child =>
        Node<WhenModifier>(Fields(("Who", Devil), ("Negate", true), ("StorylineIs", Chapter[chapter])), child);

    // The chapter gate on a talk: later chapters' talks stay closed.
    private static Condition[] FromChapter(int chapter) => Enumerable.Range(0, chapter).Select(NotChapter).ToArray();

    private static Condition Ready(Role who) => child =>
        Node<WhenModifier>(Fields(("Who", who), ("ReadyToInteract", OptionalBool.True)), child);

    // ---------------------------------------------------------------- schedule entries

    // A Schedule Entry with Manual Id, so the rule log names it. Body nodes run in order under it.
    private static void Entry(Role role, int from, int to, string id, string destination, Condition[] when, params Spec[] body) =>
        AddEntry(role, from, to, id, destination, when, true, null, body);

    private static void Hidden(Role role, int from, int to, string id, string destination, Condition[] when, params Spec[] body) =>
        AddEntry(role, from, to, id, destination, when, false, null, body);

    private static void AddEntry(Role role, int from, int to, string id, string destination, Condition[] when, bool visible,
        string start, Spec[] body, string hideAt = null, float wait = 0f)
    {
        body = body.Where(node => node != null).ToArray();
        if (!body.Any(AlwaysSaysSomething)) body = body.Append(Quiet()).ToArray();
        CheckSetOrder(id, when, body);
        Spec entry = ScheduleEntryNode(id, destination, visible, start, hideAt,
            body.Length == 1 ? body[0] : Node<SequenceComposite>(body));
        if (wait > 0f) entry = Delayed(wait, entry); // it begins this long after it's picked, staying put meanwhile
        s_Placed.Add(new Placed
        {
            From = from, To = to, Role = role, Id = id, Destination = destination ?? start, Spec = Under(when, entry),
        });
    }

    private static Spec ScheduleEntryNode(string id, string destination, bool visible, string start, string hideAt, params Spec[] children)
    {
        var fields = new List<(string, object)>
        {
            ("Id", id), ("ManualId", true), ("DestinationLocation", Spot(destination)), ("Visible", visible),
        };
        if (hideAt != null) fields.Add(("HideAtLocation", Spot(hideAt)));
        if (start != null)
        {
            fields.Add(("StartLocation", Spot(start)));
            fields.Add(("TeleportToStart", true));
        }
        return Node<ScheduleEntryModifier>(fields.ToArray(), children);
    }

    // Whether the entry's body has a Default Say Auto that no condition can switch off.
    private static bool AlwaysSaysSomething(Spec spec)
    {
        if (spec == null || typeof(ConditionModifier).IsAssignableFrom(spec.Type) || spec.Type == typeof(OnSongModifier)
            || spec.Type == typeof(OnPlayerModifier)) return false;
        if (spec.Type != typeof(SaysAutoAction)) return spec.Children.Any(AlwaysSaysSomething);
        return spec.Fields.Any(field => field.Name == "Mode" && (AutoSayMode)field.Value == AutoSayMode.Default);
    }

    // The Sets under a conversation apply one after another, each only while the Whens above the entry still hold. So one
    // that changes a Fact those check has to come last, or the Sets after it are skipped.
    private static void CheckSetOrder(string id, Condition[] when, Spec[] body)
    {
        object Field(Spec spec, string name) => spec.Fields.FirstOrDefault(field => field.Name == name).Value;
        IEnumerable<Spec> Below(Spec spec) => spec == null ? Enumerable.Empty<Spec>() : spec.Children.SelectMany(Below).Prepend(spec);

        var checkedFacts = new HashSet<(object, object)>(Below(Under(when, null))
            .Where(spec => Field(spec, "Fact") != null).Select(spec => (Field(spec, "Who"), Field(spec, "Fact"))));
        foreach (Spec talk in body.SelectMany(Below).Where(spec => spec.Type == typeof(ConversationInteractionModifier)))
        {
            bool changed = false;
            foreach (Spec set in talk.Children.Where(child => child?.Type == typeof(SetStateAction)))
            {
                if (changed) Debug.LogError($"[Story] {id}: a Set follows one that changes a Fact the entry checks, so it would be skipped.");
                changed |= checkedFacts.Contains((Field(set, "Who"), Field(set, "Fact")));
            }
        }
    }

    // Fact cues and Devil scenes: rules that aren't tied to a Schedule Entry.
    private static void Rule(Role role, int from, int to, Condition[] when, Spec spec) => s_Rules.Add((from, to, role, Under(when, spec)));

    // ---------------------------------------------------------------- script lines

    private static Line Get(string id)
    {
        if (s_Lines.TryGetValue(id, out Line line))
        {
            s_Used.Add(id);
            return line;
        }
        Debug.LogError($"[Story] The script has no line \"{id}\".");
        return new Line { id = id, speaker = "Devil", text = $"<missing {id}>", bubble = "Normal", reward = "", result = "" };
    }

    // The lines with these ids, each followed by any added after it: "CB06-Q3a" in the script, or an extension line
    // placed after it.
    private static IEnumerable<Line> Pick(params string[] ids)
    {
        foreach (string id in ids)
        {
            foreach (Line line in WithAdded(id)) yield return line;
            foreach (string added in s_Order.Where(other => other.Length == id.Length + 1 && other.StartsWith(id) && char.IsLower(other[id.Length])))
                foreach (Line line in WithAdded(added)) yield return line;
        }
    }

    // the line, then the extension lines placed after it, and after those
    private static IEnumerable<Line> WithAdded(string id) =>
        s_After.TryGetValue(id, out List<string> added) ? added.SelectMany(WithAdded).Prepend(Get(id)) : new[] { Get(id) };

    // a conversation's line ids, then the extension lines that end it
    private static string[] WithAppended(string talkId, string[] ids) =>
        s_Appended.TryGetValue(talkId, out List<string> more) ? ids.Concat(more).ToArray() : ids;

    // a talk's lines, each followed by the lines simultaneous with it in simultaneousIndex order, listed or not
    private static Line[] Chained(IEnumerable<Line> picked)
    {
        List<Line> lines = picked.ToList();
        var ids = new HashSet<string>(lines.Select(line => line.id));
        var chained = new List<Line>();
        foreach (Line line in lines.Where(line => !Linked(line) || !ids.Contains(line.simultaneousWithId)))
        {
            chained.Add(line);
            chained.AddRange(s_Order.Where(id => s_Lines[id].simultaneousWithId == line.id).OrderBy(id => s_Lines[id].simultaneousIndex).Select(Get));
        }
        return chained.ToArray();
    }

    private static bool Linked(Line line) => !string.IsNullOrEmpty(line.simultaneousWithId);

    // right after the line it's simultaneous with, or after another line of the same chain
    private static bool WithPrevious(Line[] lines, int i) => i > 0 && Linked(lines[i]) &&
        (lines[i - 1].id == lines[i].simultaneousWithId || lines[i - 1].simultaneousWithId == lines[i].simultaneousWithId);

    private static Role SpeakerOf(Line line) => line.speaker == "Red Baron" ? Baron : (Role)Enum.Parse(typeof(Role), line.speaker);

    // 22 cps
    // How long a line takes to read: its letters, not the tags around them.
    //private static float Seconds(string text) =>
    //    Mathf.Clamp(1.4f + Regex.Replace(text, "<[^>]*>", "").Length * 0.045f, 2.2f, 7f);

    // slower speed 15 cps
    //private static float Seconds(string text) =>
    //Mathf.Clamp(1f + Regex.Replace(text, "<[^>]*>", "").Length / 15f, 2f, 7f);

    // C: 12 cps
    private static float Seconds(string text) =>
        Mathf.Clamp(1f + Regex.Replace(text, "<[^>]*>", "").Length / 12f, 2.5f, 8f);

    // D: 10 cps
    //private static float Seconds(string text) =>
    //    Mathf.Clamp(1.2f + Regex.Replace(text, "<[^>]*>", "").Length / 10f, 3f, 9f);

    // song and journal bubbles, and the speeches on the clock: 22 cps, up to 7 seconds
    private static float BubbleSeconds(string text) =>
        Mathf.Clamp(1.4f + Regex.Replace(text, "<[^>]*>", "").Length * 0.045f, 2.2f, 7f);

    // A key named in the script as [Q], [Space] and so on shows larger, bold and white, which stands out on the Devil's
    // dark bubble.
    private static string WithKeys(string text) => Regex.Replace(text ?? "", @"\[(Q|E|R|F|P|C|Space|Shift)\]",
        "<size=135%><color=#FFFFFF><b>$1</b></color></size>");

    private static string JournalTitle(Line line)
    {
        int at = (line.result ?? "").IndexOf("Journal:", StringComparison.Ordinal);
        if (at < 0) return null;
        string title = line.result.Substring(at + "Journal:".Length).Split('(')[0].Trim();
        return char.ToUpper(title[0]) + title.Substring(1);
    }

    // What the journal records for a journal line: its title (the line itself unless the script names one) with the
    // script's note on where and when under it, so the player can find that person again. The bubble shows only the line.
    private static string JournalNote(Line line)
    {
        string title = JournalTitle(line);
        return string.IsNullOrEmpty(line.where) ? title : $"{title ?? line.text}\n<size=80%><i>{line.where}</i></size>";
    }

    // for test starts: every song in the script, by id
    internal static string[] SongIds() => JsonUtility.FromJson<Data>(File.ReadAllText(k_Data)).songs.Select(song => song.id).ToArray();

    // for test starts: who gives the song last in the script
    internal static Role SongGiver(string id)
    {
        Data data = JsonUtility.FromJson<Data>(File.ReadAllText(k_Data));
        string title = data.songs.Find(song => song.id == id)?.title;
        Line line = data.lines.FindLast(given => given.bubble == "Song" && (given.reward ?? "").Replace("Gets:", "").Trim() == title);
        return line != null ? SpeakerOf(line) : Role.Default;
    }

    // for test starts: the journal a normal game would hold by this chapter, the journal bubbles of the chapters before
    // it (by id), titled as their bubbles store them so they show as taken
    internal static List<JournalEntry> JournalBefore(int chapter)
    {
        // a line counts for the last chapter with a prefix of it: the sober pitch (CB08B) is chapter 2's, not CB's
        string[][] byChapter = { new[] { "T0" }, new[] { "CB", "SL01" }, new[] { "CB08B", "RA", "DS3", "DS4", "SL02", "SD" } };
        return JsonUtility.FromJson<Data>(File.ReadAllText(k_Data)).lines
            .Where(line => line.bubble == "Journal" && Array.FindLastIndex(byChapter, ids => ids.Any(line.id.StartsWith)) is var c
                           && c >= 0 && c < chapter)
            .Select(line =>
            {
                line.text = WithKeys(line.text);
                return new JournalEntry { title = JournalNote(line) ?? line.text, from = SpeakerOf(line) };
            }).ToList();
    }

    // One conversation line: Say, Say Multi (another speaker) or Devil Says, which shows over the player.
    private static Spec SayLine(Role host, Line line, bool withPrevious)
    {
        Role speaker = SpeakerOf(line);
        BubbleType type = line.bubble == "Journal" ? BubbleType.Journal : line.bubble == "Song" ? BubbleType.Song
            : line.bubble == "Devil" ? BubbleType.Devil : BubbleType.Basic;
        string journal = type == BubbleType.Journal ? JournalNote(line) : null;
        if (speaker == Devil && type != BubbleType.Song)
            return Node<DevilSaysAction>(Fields(("Line", line.text), ("Type", type), ("AbsorbedJournalTitle", journal),
                ("LengthSeconds", line.seconds), ("SkipWith", SkipWith(line)), ("SimultaneousWithPrevious", withPrevious)));
        if (type == BubbleType.Devil) type = BubbleType.Basic;
        if (!string.IsNullOrEmpty(line.skipWith)) Debug.LogError($"[Story] {line.id} has skipWith, but only Devil Says lines use it.");

        Song song = null;
        if (type == BubbleType.Song)
        {
            string title = (line.reward ?? "").Replace("Gets:", "").Trim();
            if (!s_Songs.TryGetValue(title, out song)) Debug.LogError($"[Story] {line.id} is a Song line but \"{line.reward}\" names no song.");
        }
        float seconds = line.seconds > 0f ? line.seconds
            : type == BubbleType.Song || type == BubbleType.Journal ? BubbleSeconds(line.text) : Seconds(line.text);
        var fields = new List<(string, object)>
        {
            ("Line", line.text), ("Type", type), ("Song", song), ("AbsorbedJournalTitle", journal), ("LengthSeconds", seconds), ("BubblePerLine", false),
            ("SimultaneousWithPrevious", withPrevious),
        };
        if (speaker == host) return Node<SayAction>(fields.ToArray());
        fields.Add(("Speaker", speaker));
        return Node<SayMultiAction>(fields.ToArray());
    }

    // skipWith names a Skip Action, e.g. "OpenInventory"; empty: Default Skip
    private static SkipAction SkipWith(Line line)
    {
        if (string.IsNullOrEmpty(line.skipWith)) return SkipAction.DefaultSkip;
        if (Enum.TryParse(line.skipWith, out SkipAction skip)) return skip;
        Debug.LogError($"[Story] {line.id} has skipWith \"{line.skipWith}\", which isn't a Skip Action.");
        return SkipAction.DefaultSkip;
    }

    // A talk the player listens to with Q. The nodes in after go under it, behind its lines: the song reactions and the
    // Sets that wait for it. With song reactions, the last line is the shiny one.
    private static Spec Talk(Role host, int from, int to, string destination, string talkId, Condition[] gate, bool autoStarts,
        string[] ids, params Spec[] after)
    {
        Line[] lines = Chained(Pick(WithAppended(talkId, ids)));
        Role[] others = lines.Select(SpeakerOf).Where(role => role != host && role != Devil).Distinct().ToArray();
        s_Talks.Add((host, from, to, destination, talkId, others));
        var children = lines.Select((line, i) => SayLine(host, line, WithPrevious(lines, i))).Concat((after ?? Array.Empty<Spec>()).Where(node => node != null)).ToArray();
        return Under(gate, Node<ConversationInteractionModifier>(
            Fields(("ConversationId", talkId), ("AutoStarts", autoStarts), ("Repeat", ConversationRepeat.Looping)), children));
    }

    // An entry hosting a talk, then the same spot without it: a talk entry is only picked while its partners are due
    // nearby, so the host waits there meanwhile instead of walking off.
    private static void TalkEntry(Role host, int from, int to, string id, string talkId, string destination, Condition[] when,
        Spec hushed, Condition[] gate, string[] lines, Spec[] after = null, Spec cue = null, bool autoStarts = false,
        string then = null)
    {
        Entry(host, from, to, id, destination, when,
            Heedful(host, from, to, destination, talkId, hushed, gate, autoStarts, lines, after, then).Prepend(cue).ToArray());
        Entry(host, from, to, id + "_Wait", destination, when);
    }

    // A talk with its hushed fragments. With a then line, once the talk has been heard that line is muttered instead.
    private static Spec[] Heedful(Role host, int from, int to, string destination, string talkId, Spec hushed,
        Condition[] gate, bool autoStarts, string[] lines, Spec[] after, string then)
    {
        after ??= Array.Empty<Spec>();
        if (then == null) return new[] { hushed, Talk(host, from, to, destination, talkId, gate, autoStarts, lines, after) };
        FactAsset heard = Fact($"Story_Heard_{talkId}", FactType.Bool);
        return new[]
        {
            hushed == null ? null : Under(If(No(host, heard)), hushed), Under(If(Yes(host, heard)), Hush(then)),
            Talk(host, from, to, destination, talkId, gate, autoStarts, lines, after.Append(Set(host, heard)).ToArray()),
        };
    }

    // ---------------------------------------------------------------- ambient speech and timers

    private static Spec Auto(Role speaker, string lines, int loops, AutoSayMode mode = AutoSayMode.Default,
        ChatterStart starts = ChatterStart.OnArrival, bool onScreen = false) =>
        Node<SaysAutoAction>(Fields(("Role", speaker), ("Lines", lines), ("SecondsPerLine", 3f), ("LoopTimes", loops),
            ("Mode", mode), ("Starts", starts), ("PlayWhenFirstOnScreen", onScreen)));

    // Nothing to say. Last in an entry that may have nothing else, so a character that moves on stops muttering what it
    // was saying before; any other Say Auto of the entry that applies wins over it.
    private static Spec Quiet() => Auto(Role.Default, Pause(600f), -1, starts: ChatterStart.Whenever);

    private static string Number(float seconds) => seconds.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
    private static string Pause(float seconds) => "|" + Number(seconds);
    private static string Said(string text, float seconds) => text + "|" + Number(seconds);

    // Holds what's below it back: a Set under a conversation, this long after the Set before it.
    private static Spec Delayed(float seconds, Spec spec) => Node<WaitModifier>(Fields(("Seconds", seconds)), spec);

    // Script lines as Say Auto lines, each shown long enough to read.
    private static string Spoken(params string[] ids) =>
        string.Join("\n", Pick(ids).Select(line => Said(line.text, Seconds(line.text))));

    // a speech said out loud on the clock, at the quicker bubble pace so it fits the day's last hour
    private static string Speech(params string[] ids) =>
        string.Join("\n", Pick(ids).Select(line => Said(line.text, BubbleSeconds(line.text))));

    // The hushed fragments of a talk, repeated while the character is on this entry.
    private static Spec Hush(params string[] ids) =>
        Auto(Role.Default, string.Join("\n", Pick(ids).Select(line => Said(line.text, 2.5f) + "\n" + Pause(4f))), -1);

    // The character's one ambient line for a timer, lasting these seconds: fragments every few seconds, then the closing
    // lines, 2 seconds each.
    private static string TimerLines(float seconds, string[] fragments, params string[] closing)
    {
        var parts = new List<string>();
        float left = seconds - closing.Length * 2f;
        string[] said = fragments == null ? Array.Empty<string>() : Pick(fragments).Select(line => line.text).ToArray();
        if (said.Length == 0) parts.Add(Pause(left));
        else
        {
            int count = Mathf.Max(said.Length, Mathf.RoundToInt(left / 7f));
            float slot = left / count, shown = Mathf.Min(2.5f, slot * 0.6f);
            for (int i = 0; i < count; i++)
                parts.Add(Pause((slot - shown) / 2f) + "\n" + Said(said[i % said.Length], shown) + "\n" + Pause((slot - shown) / 2f));
        }
        parts.AddRange(closing.Select(text => Said(text, 2f)));
        return string.Join("\n", parts);
    }

    private static Spec AutoOnly(string id, string lines, Spec[] sets) =>
        Node<ConversationInteractionModifier>(Fields(("ConversationId", id)),
            new[] { Auto(Role.Default, lines, 1) }.Concat(sets).ToArray());

    // An autosay-only conversation of one character: mutters its fragments for a while, then the Sets apply.
    private static Spec Timer(string id, float seconds, string[] fragments, params Spec[] sets) =>
        AutoOnly(id, TimerLines(seconds, fragments), sets);

    private static Spec Timer(string id, float seconds, string[] fragments, string[] closing, params Spec[] sets) =>
        AutoOnly(id, TimerLines(seconds, fragments, closing), sets);

    // An autosay-only conversation: after delay seconds the character says the lines, then the Sets apply.
    private static Spec After(string id, float delay, string[] ids, params Spec[] sets) =>
        AutoOnly(id, delay > 0f ? Pause(delay) + "\n" + Spoken(ids) : Spoken(ids), sets);

    // The lines of several speakers as one Say Auto each: a speaker says its own and pauses through the others'.
    private static Dictionary<Role, string> Timelines(Line[] lines, float[] seconds) =>
        lines.Select(SpeakerOf).Distinct().ToDictionary(role => role, role => string.Join("\n",
            Enumerable.Range(0, Array.FindLastIndex(lines, line => SpeakerOf(line) == role) + 1)
                .Select(i => SpeakerOf(lines[i]) == role ? Said(lines[i].text, seconds[i]) : Pause(seconds[i]))));

    // A conversation said out loud, nothing to press: the host's lines start when it arrives, the others answer in turn
    // from the same moment. The Sets apply once it has all been said. The others are checked to be due near meeting,
    // unless it's null (said across the room). pace: seconds per line, 0 for as long as each takes to read.
    private static Spec Scene(Role host, int from, int to, string meeting, string id, string[] ids, float pace, params Spec[] sets) =>
        Staged(host, from, to, meeting, id, ids, pace, 0f, false, sets);

    // a Scene pace: each line as long as a song or journal bubble, quicker than talk lines, for scenes on the clock
    private const float AtBubblePace = -1f;

    // A Scene that starts after lead seconds, and with onScreen only once the camera can see it.
    private static Spec Staged(Role host, int from, int to, string meeting, string id, string[] ids, float pace, float lead,
        bool onScreen, params Spec[] sets)
    {
        List<Spec> children = Voices(host, WithAppended(id, ids), pace, lead, onScreen, out _, out Role[] others);
        if (meeting != null) s_Talks.Add((host, from, to, meeting, id, others));
        children.AddRange(sets.Where(set => set != null));
        return Node<ConversationInteractionModifier>(Fields(("ConversationId", id)), children.ToArray());
    }

    // A scene's Say Autos, one per speaker; seconds: how long it lasts, the host's to its end
    private static List<Spec> Voices(Role host, string[] ids, float pace, float lead, bool onScreen, out float seconds, out Role[] others)
    {
        Line[] lines = Pick(ids).ToArray();
        float[] each = lines.Select(line => pace > 0f ? pace : pace == AtBubblePace ? BubbleSeconds(line.text) : Seconds(line.text)).ToArray();
        Dictionary<Role, string> said = Timelines(lines, each);
        others = said.Keys.Where(role => role != host).ToArray();

        // The host's runs to the end of the scene, so the Sets wait for the last answer.
        int after = Array.FindLastIndex(lines, line => SpeakerOf(line) == host) + 1;
        string own = said.TryGetValue(host, out string hostLines) ? hostLines : "";
        string rest = Pause(each.Skip(after).Sum() + 0.5f);
        string first = lead > 0f ? Pause(lead) + "\n" : "";
        seconds = lead + each.Sum() + 0.5f;
        var voices = new List<Spec> { Auto(Role.Default, first + own + "\n" + rest, 1, onScreen: onScreen) };
        voices.AddRange(said.Keys.Where(role => role != host).Select(role =>
            Ready(host)(Auto(role, first + said[role], 1, AutoSayMode.Reply, ChatterStart.Whenever, onScreen))));
        return voices;
    }

    // ---------------------------------------------------------------- songs and states

    private static Spec OnSong(Song song, params Spec[] reactions) =>
        Node<OnSongModifier>(Fields(("Song", song), ("MakeLastLineCanReply", true), ("AllListenersHear", true)), reactions);

    // Seconds each answer to a song stays up; quick ones are for where the player is about to follow the speaker.
    private const float Reply = 3.5f, QuickReply = 2.5f;

    // Spoken answers to a song, shown over their speakers, in order.
    private static Spec[] Replies(params string[] ids) => Replies(Reply, ids);

    // A line's own seconds wins; with no text it's a pause, no bubble, before the next one.
    private static Spec[] Replies(float seconds, params string[] ids)
    {
        Line[] lines = Pick(ids).ToArray();
        return Timelines(lines, lines.Select(line => line.seconds > 0f ? line.seconds : seconds).ToArray())
            .Select(said => Auto(said.Key, said.Value, 1, AutoSayMode.Reply, ChatterStart.Whenever)).ToArray();
    }

    private static Spec[] All(Spec[] replies, params Spec[] more) => replies.Concat(more).ToArray();

    // A wrong song: the script's RH replies, in order, but it solves nothing and costs coherence. It leaves the bubble to
    // the On Songs beside it, and isn't heard by anyone. A line added after one ("RH02a", or an extension line) joins it.
    private static Spec Herring(Song song, params string[] ids) =>
        Node<OnSongModifier>(Fields(("Song", song), ("MakeLastLineCanReply", false), ("AllListenersHear", false),
            ("LoseCoherence", true)), Replies(ids));

    // an FMOD event played at the character, e.g. Sound("SFX/Characters/Female/Queen No"), applying like a Set
    private static Spec Sound(string path) => Node<PlaySoundAction>(Fields(("Sound", path)));

    // under a Talk: played as the player starts it, delay seconds in
    private static Spec SoundOnStart(string path, float delay = 0f) =>
        Node<PlaySoundAction>(Fields(("Sound", path), ("OnConversationStart", true), ("DelaySeconds", delay)));

    private static Spec Set(Role who, FactAsset fact, float value = 1f) =>
        Node<SetStateAction>(Fields(("Who", who), ("Fact", fact), ("FactValue", value), ("WaitForInteraction", true)));

    private static Spec SetChapter(int chapter) =>
        Node<SetStorylineAction>(Fields(("Who", Devil), ("ToStoryline", Chapter[chapter]), ("WaitForInteraction", true)));

    // The screen fades to black and the credits roll.
    private static Spec Win() => Scripted(s_Win);

    // a Scripted Event started where a Set would apply
    private static Spec Scripted(ScriptedEvent scripted) =>
        Node<ScriptedEventAction>(Fields(("Event", scripted), ("WaitForInteraction", true)));

    private static Spec State(Role who, EmotionalState emotion = EmotionalState.NoValue, DrunkLevel drunk = DrunkLevel.NoValue,
        Activity activity = Activity.NoValue)
    {
        var fields = new List<(string, object)> { ("Who", who), ("WaitForInteraction", true) };
        if (emotion != EmotionalState.NoValue) fields.Add(("Emotion", emotion));
        if (drunk != DrunkLevel.NoValue) fields.Add(("Drunk", drunk));
        if (activity != Activity.NoValue) fields.Add(("Activity", activity));
        return Node<SetStateAction>(fields.ToArray());
    }

    // Applies the states each time the conditions around it start to hold (under an entry: each time it begins).
    private static Spec Cue(params Spec[] sets) =>
        Node<OnPlayerModifier>(Fields(("Check", s_Distance), ("Compare", NumberCompare.AtLeast), ("Value", 0f)), sets);

    private static Spec Feels(EmotionalState emotion) => Cue(State(Role.Default, emotion));

    // Only once the character has arrived, so nobody dances on the way.
    private static Spec Dances(EmotionalState emotion = EmotionalState.NoValue) =>
        Ready(Role.Default)(Cue(State(Role.Default, emotion, activity: Activity.Dancing)));

    private static Spec Starts(EmotionalState emotion = EmotionalState.NoValue, DrunkLevel drunk = DrunkLevel.NoValue)
    {
        var fields = new List<(string, object)>();
        if (emotion != EmotionalState.NoValue) fields.Add(("Emotion", emotion));
        if (drunk != DrunkLevel.NoValue) fields.Add(("Drunk", drunk));
        return Node<SetInitialStateAction>(fields.ToArray());
    }

    // ---------------------------------------------------------------- checks

    // A destination cut off from the rest of the floor makes its character stop short, e.g. on the gallery above it.
    private static void CheckWalkable(Dictionary<string, Vector3> spots)
    {
        if (!NavMesh.SamplePosition(spots[CarpetCenter], out NavMeshHit hall, 1.5f, NavMesh.AllAreas)) return;
        var path = new NavMeshPath();
        foreach (string destination in s_Placed.Where(p => p.Role != Devil && p.Destination != null).Select(p => p.Destination).Distinct())
        {
            bool reached = NavMesh.SamplePosition(spots[destination], out NavMeshHit there, 0.5f, NavMesh.AllAreas)
                           && NavMesh.CalculatePath(hall.position, there.position, NavMesh.AllAreas, path)
                           && path.status == NavMeshPathStatus.PathComplete;
            if (!reached) Debug.LogError($"[Story] Nobody can walk to \"{destination}\": it's off the NavMesh or cut off from the hall.");
        }
    }

    // Warns about a clock that doesn't match the schedules, about characters off their graph or unreachable spots, and
    // about talks whose partners have no entry close enough in the open scene, so they could never be offered.
    private static void CheckScene()
    {
        if (UnityEngine.SceneManagement.SceneManager.GetActiveScene().path != ScenePath)
        {
            Debug.LogWarning($"[Story] Open {ScenePath} and rebuild to check the clock and the talk spots.");
            return;
        }
        var clock = UnityEngine.Object.FindAnyObjectByType<AdvancingClock>();
        if (clock == null || clock.StartHour != FirstHour || clock.EndHour != LastHour)
            Debug.LogWarning($"[Story] The story needs a clock from {FirstHour} to {LastHour}" +
                             (clock == null ? "; the scene has none." : $"; this one goes from {clock.StartHour} to {clock.EndHour}."));
        var spots = UnityEngine.Object.FindObjectsByType<NavigationTarget>(FindObjectsInactive.Include)
            .GroupBy(t => t.name).ToDictionary(g => g.Key, g => g.First().transform.position);
        int missing = 0;
        foreach (string destination in s_Placed.Select(p => p.Destination).Where(d => d != null).Distinct())
            if (!spots.ContainsKey(destination))
            {
                Debug.LogError($"[Story] The scene has no navpoint \"{destination}\". Run Tools > Rules > Set Up Story Scene.");
                missing++;
            }
        foreach (NpcSchedule npc in UnityEngine.Object.FindObjectsByType<NpcSchedule>(FindObjectsInactive.Exclude))
        {
            if (!Cast.Contains(npc.role) || !npc.TryGetComponent(out BehaviorGraphAgent agent)) continue;
            if (agent.Graph == null || AssetDatabase.GetAssetPath(agent.Graph) != GraphPath(npc.role))
                Debug.LogWarning($"[Story] {npc.name} doesn't run {GraphPath(npc.role)}. Run Tools > Rules > Set Up Story Scene.", npc);
        }
        if (missing > 0) return;
        CheckWalkable(spots);
        foreach (var talk in s_Talks)
        foreach (Role other in talk.Others)
        {
            bool near = s_Placed.Any(p => p.Role == other && p.From < talk.To && p.To > talk.From && p.Destination != null
                && Vector3.Distance(spots[p.Destination], spots[talk.Destination]) <= NpcWorld.MeetingRadius);
            if (!near)
                Debug.LogWarning($"[Story] Talk {talk.Talk} ({talk.Host} at {talk.Destination}): {other} has no entry within " +
                                 $"{NpcWorld.MeetingRadius} units during hours {talk.From}-{talk.To}.");
        }
    }
}
