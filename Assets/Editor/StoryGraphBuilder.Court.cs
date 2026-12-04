using System.Collections.Generic;
using System.Linq;
using Unity.Behavior;
using static RuleGraphBuilder;

// The court: where everyone is in each phase of the day, what they say, and what the songs do.
// A character with two entries that could apply at once follows the one that checks more (a storyline check beats any
// number of facts), so entries here are written to differ in that, or to exclude each other.
// A scene moves on as soon as its talk has been heard; a short timer moves it on otherwise. A talk that ends on a
// sparkling bubble moves it on when a song lands, and the timer does when nothing was sung. The tutorial has no timers,
// and nor does the Commander's boast: only a song ends it.
internal static partial class StoryGraphBuilder
{
    // Navigation points (Tools > Rules > Set Up Story Scene adds the ones the scene is missing).
    private const string Throne = "P1_King_Throne", QueensThrone = "P1_Queen_Throne", StairsTop = "P1_King_StairsTop",
        BelowStairs = "P1_Visitor_BelowStairs", Waiting = "P1_Chancellor_Waiting", ByKing = "P1_Commander_ByKing",
        TreasurerSpot = "P1_Chancellor_AtTreasurerSpot", KingsRoom = "Bern_Main_KingsRoom",
        NorthTableLeft = "Bern_Main_NorthTable_Left", NorthTableRight = "Bern_Main_NorthTable_Right",
        SouthTable = "Bern_Main_SouthTable_Right", Gallery = "Story_Priest_Gallery",
        GalleryEnd = "Bern_Gallery_Bathroom_Right", DuchessStart = "Bern_Main_SouthNoDoor_Right",
        CarpetNorth = "Bern_Main_Carpet_North",
        CarpetCenter = "Bern_Main_Carpet_Center", UnderGallery = "Bern_Main_UnderGallery_NorthDoor_Left",
        Statue = "Bern_Main_NorthStatue_Left", SouthDoor = "Bern_Main_SouthDoor_Left",
        DevilSpot = "Story_Devil_Intro", PlayerSpot = "Main Character", KnightAlone = "Story_Knight_Alone",
        BehindKingsDoor = "Behind_South_East_Door", AtKingsDoor = "Tight_South_East_Door", AtNorthEastDoor = "Tight_North_East_Door";

    // The dance goes round nine spots, the ninth the Inquisitor's when he joins in; the speech's listeners stand on seven
    // below the throne.
    internal const int RingSpots = 9, CrowdSpots = 7;
    internal static string RingSpot(int seat) => $"Story_Ring_{seat % RingSpots + 1}";
    internal static string CrowdSpot(int number) => $"Story_Crowd_{number}";

    // The partner spots beside a navpoint, for talks.
    private static string Beside(string spot) => spot + "_B";
    private static string Third(string spot) => spot + "_C";

    // up to the King's door in sight, then behind it out of sight until the next entry, which starts at the door
    private static void ToKingsRoom(Role role, int from, int to, string id, Condition[] when, params Spec[] body) =>
        AddEntry(role, from, to, id, AtKingsDoor, when, true, null, body, BehindKingsDoor);

    // up against the north-east door in sight, gone there until the next entry, which starts from it
    private static void OutNorthEast(Role role, int from, int to, string id, Condition[] when, params Spec[] body) =>
        AddEntry(role, from, to, id, AtNorthEastDoor, when, true, null, body, AtNorthEastDoor);

    private const int WineRounds = 12;
    private const float FollowsKing = 5f; // seconds after ten the Inquisitor sets off for the King's door
    private const float InsideSeconds = 8f; // chapter 2: how long the Inquisitor stays in the King's room
    private const float ConfessGrace = 13f; // how long the lovers wait for the jester to listen before saying it aloud
    private static readonly string[] ConfessionLines = { "RA05-1", "RA05-2", "RA05-3", "RA05-4", "RA05-5", "RA05-6", "RA05-7", "RA05-8" };
    private const float FindsAfter = 12f;   // then how long the Queen dances on before she goes to the King

    private static void Court()
    {
        TutorialChain(true);
        TutorialGossip();
        TutorialChain(false);
        KingDay();
        QueenDay();
        KnightDay();
        PrincessDay();
        DuchessDay();
        CommanderDay();
        PriestDay();
        ChancellorDay();
        TreasurerDay();
        InquisitorDay();
        Dance();
        SpeechCrowd();
        Moods();
    }

    // Flirting, asking and confessing at the far end of the gallery. In the tutorial they last all day and only the player moves them on, with each
    // step kept on the Devil for the next try; from chapter 1 they play in the first phase, moved on by timers as well.
    private static void TutorialChain(bool tutorial)
    {
        int to = tutorial ? End : P2;
        string suffix = tutorial ? "_Ch0" : "";
        Condition chapter = tutorial ? InChapter(0) : NotChapter(0);
        Spec Step(int step) => tutorial ? Set(Devil, TutorialStep, step) : null;

        // Knight
        TalkEntry(Knight, P1, to, "Kn_Flirt" + suffix, "T02", SouthTable, If(chapter), Hush("T02-H1", "T02-H3"), null,
            new[] { "T02-Q1", "T02-Q2", "T02-Q3", "T02-Q4", "T02-Q5", "T02-Q6", "T02-Q7", "T02-Q8" },
            new[] { Step(1), Set(Knight, Confession, 1) });
        // In the tutorial he goes as soon as they've been heard, and only asks where the jester can see it.
        Entry(Knight, P1, to, "Kn_Ask" + suffix, Beside(Gallery),
            tutorial ? If(chapter, FactIs(Knight, Confession, 1))
                : If(chapter, FactIs(Knight, Confession, 1), AtLeast(King, AudienceStep, 2)),
            Staged(Knight, P1, to, Beside(Gallery), "T04", new[] { "T04-1", "T04-2", "T04-3", "T04-4" }, 1.5f, 0f, tutorial,
                Step(2), Set(Knight, Confession, 2)));
        TalkEntry(Knight, P1, to, "Kn_Bath" + suffix, "T05", Beside(GalleryEnd), If(chapter, FactIs(Knight, Confession, 2)),
            Hush("T05-H1", "T05-H3"), null,
            new[] { "T05-Q1", "T05-Q2", "T05-Q3", "T05-Q4", "T05-Q5", "T05-Q6", "T05-Q7", "T05-Q8" },
            new[] { State(Knight, EmotionalState.Sad), Step(3), Set(Knight, Confession, 3) });
        // On his own near the gossip, after telling the Father (said on the way out) that he'll go cry.
        Entry(Knight, P1, to, "Kn_Cry" + suffix, KnightAlone, If(chapter, AtLeast(Knight, Confession, 3)),
            Auto(Role.Default, Spoken("T05-A1"), 1, starts: ChatterStart.Whenever), Feels(EmotionalState.Sad));

        // Priest, in the tutorial: up to the gallery as soon as the Knight is on his way, and his audience counts as over.
        if (tutorial)
            Entry(Priest, P1, to, "Pr_Gallery" + suffix, Gallery, If(chapter, FactIs(Knight, Confession, 1)),
                Under(If(FactIs(King, AudienceStep, 2, NumberCompare.Below)), Cue(Set(King, AudienceStep, 2))));

        // Princess
        if (tutorial)
            Entry(Princess, P1, to, "Prn_Flirt" + suffix, Beside(SouthTable), If(chapter),
                Under(If(FactIs(Knight, Confession, 1, NumberCompare.Below)), Hush("T02-H2")),
                Under(If(AtLeast(Knight, Confession, 1)), Hush("T02-Z1")));
        else
            Entry(Princess, P1, to, "Prn_Flirt", Beside(SouthTable), If(chapter, FactIs(Knight, Confession, 0)),
                Timer("Prn_Flirt", 6f, new[] { "T02-H2" }, Set(Knight, Confession, 1)));

        // Priest: led away to hear it
        Entry(Priest, P1, to, "Pr_Bath" + suffix, GalleryEnd, If(chapter, FactIs(Knight, Confession, 2)),
            tutorial ? Hush("T05-H2")
                : Timer("Pr_Bath", 4f, new[] { "T05-H2" }, State(Knight, EmotionalState.Sad), Set(Knight, Confession, 3)));
    }

    // The tutorial's last steps: the gossip, the song and the telling-off. Later chapters do without the gossip.
    private static void TutorialGossip()
    {
        Condition chapter = InChapter(0);

        TalkEntry(Princess, P1, End, "Prn_Gossip_Ch0", "T06", Beside(SouthTable),
            If(chapter, AtLeast(Knight, Confession, 3), NotHeard(Princess, Girlfriend)), Hush("T06-H2"), null,
            new[] { "T06-Q1", "T06-Q2", "T06-Q3", "T06-J", "T06-Q4", "T06-Q5" }, new[]
            {
                OnSong(Girlfriend, All(Replies(QuickReply, "T06-R1", "T06-R2"), State(Princess, EmotionalState.Angry))),
                Herring(KingKnows, "RH08"),
            }, then: "T06-Z1");
        // Once the song lands she leaves the Duchess and goes over to him, then stays away from him. The two mutter until
        // the jester listens, which they can as soon as she gets there, and the tutorial ends on that, so its journal
        // note can be taken.
        Condition[] due = If(chapter, Heard(Princess, Girlfriend), No(Knight, ToldOff));
        Entry(Princess, P1, End, "Prn_TellOff_Ch0", Beside(KnightAlone), due,
            Hush("T08-H1"),
            Talk(Princess, P1, End, Beside(KnightAlone), "T08", null, false,
                new[] { "T08-1", "T08-2", "T08-3", "T08-4", "T08-J", "T08-5" },
                Set(Princess, SawTellOff), State(Knight, EmotionalState.Sad), Set(Knight, ToldOff)));
        Entry(Knight, P1, End, "Kn_Caught_Ch0", KnightAlone, due.Append(AtLeast(Knight, Confession, 3)).ToArray(),
            Hush("T08-H2"), Feels(EmotionalState.Sad));
        Entry(Princess, P1, End, "Prn_Told_Ch0", Beside(SouthTable), If(chapter, Yes(Knight, ToldOff)), Hush("T08-Z1"));

        // She stays out of the way until the Knight leaves the table, then joins the Princess.
        Entry(Duchess, P1, End, "D_Start_Ch0", DuchessStart, If(chapter));
        Entry(Duchess, P1, End, "D_Gossip_Ch0", Third(SouthTable), If(chapter, AtLeast(Knight, Confession, 1)),
            Hush("T06-H1"), Feels(EmotionalState.Happy));
    }

    private static void KingDay()
    {
        // Phase 1: the audiences, then calling for wine.
        TalkEntry(King, P1, P2, "K_Throne", "RA01", Throne, If(FactIs(King, AudienceStep, 0)), Hush("RA01-H2"), FromChapter(1),
            new[] { "RA01-Q1", "RA01-Q2", "RA01-Q3", "RA01-Q4", "RA01-Q5", "RA01-Q6" },
            new[] { Set(King, AudienceStep, 1) }, Starts(drunk: DrunkLevel.Tipsy));
        TalkEntry(King, P1, P2, "K_AudPr", "CB01", StairsTop, If(FactIs(King, AudienceStep, 1)), Hush("CB01-H2"), FromChapter(1),
            new[] { "CB01-Q1", "CB01-Q2", "CB01-Q3", "CB01-Q4", "CB01-Q5", "CB01-Q6" }, new[] { Set(King, AudienceStep, 2) });
        TalkEntry(King, P1, P2, "K_AudCh", "CB03", StairsTop, If(FactIs(King, AudienceStep, 2)), Hush("CB03-H1"), FromChapter(1),
            new[] { "CB03-Q1", "CB03-Q2", "CB03-Q3", "CB03-Q4", "CB03-Q5", "CB03-Q6" }, new[] { Set(King, AudienceStep, 3) });
        TalkEntry(King, P1, P2, "K_AudCo", "CB04", StairsTop, If(FactIs(King, AudienceStep, 3)), Hush("CB04-H2"), FromChapter(1),
            new[] { "CB04-Q1", "CB04-Q2", "CB04-Q3", "CB04-Q4", "CB04-Q5", "CB04-Q6", "CB04-Q7", "CB04-Q8", "CB04-Q9" },
            new[] { Set(King, AudienceStep, 4) });
        Entry(King, P1, P2, "K_Sober", StairsTop, If(Yes(Commander, Distracted)),
            Scene(King, P1, P2, null, "CB13", new[] { "CB13-4", "CB13-5" }, 0f));
        Entry(King, P1, P2, "K_Wine", StairsTop, If(AtLeast(King, AudienceStep, 4), No(Commander, Distracted)),
            Auto(Role.Default, string.Join("\n", Pick("CB05-1", "CB05-3", "CB05-5", "CB05-7").Select(l => Said(l.text, 2.5f) + "\n" + Pause(3.5f))), -1));

        // Phase 2: the Treasurer's pitch.
        Entry(King, P2, P3, "K_P2Sober", StairsTop, If(Yes(Commander, Distracted)), Hush("CB08B-H1"),
            Cue(State(Role.Default, EmotionalState.Neutral, DrunkLevel.Sober)));
        Entry(King, P2, P3, "K_P2", StairsTop, null, Timer("K_P2", 30f, new[] { "CB08-H2" }, Set(King, PitchDone)),
            Cue(State(Role.Default, drunk: DrunkLevel.Drunk)));
        Entry(King, P2, P3, "K_P2Done", StairsTop, If(Yes(King, PitchDone)), Hush("CB08B-Z2"),
            Cue(State(Role.Default, drunk: DrunkLevel.Drunk)));

        // Phase 3: wasted on the throne, taken to bed, or blessing the lovers.
        Entry(King, P3, P4, "K_P3", Throne, null, Auto(Role.Default, Spoken("RA03-1", "RA03-2", "RA03-3"), 1),
            Cue(State(Role.Default, drunk: DrunkLevel.Wasted)));
        Entry(King, P3, P4, "K_Blessed", StairsTop, If(Yes(Queen, Confessed), No(King, KingRests)),
            Timer("K_Blessed", 4f, null, Set(King, KingRests)));
        ToKingsRoom(King, P3, P4, "K_Rest", If(Yes(King, KingRests)), InRoom("K_Rest"));
        // The confession can only be listened to with him there to hear it, even if he had been taken to rest.
        Entry(King, P3, P5, "K_Confess", Throne, If(Yes(Queen, Confessing), No(Queen, Confessed)));
        Entry(King, P3, P4, "K_P3Sober", Throne, If(Yes(Commander, Distracted), No(King, KingRests), No(Queen, Confessed)));

        // Phase 4: alone with the speech.
        ToKingsRoom(King, P4, P5, "K_P4", null, InRoom("K_P4"));
        // chapter 2, killed: out of sight in his room, he counts down the Queen's dance before she comes to him; a wait on her
        // own entry would freeze her in the round while it turns
        AddEntry(King, P4, P5, "K_Killed", AtKingsDoor, If(Yes(Inquisitor, KingKilled)), false, null,
            new[] { AutoOnly("K_Killed", Pause(FindsAfter), new[] { Set(Queen, GoesToKing) }) }, BehindKingsDoor);

        // Phase 5: the speech. The court gathers while he walks over, from his room on most days, and he starts a beat
        // after he gets there. The speech and what follows it have to fit in the day's last hour.
        Entry(King, P5, End, "K_S1", StairsTop, null,
            Auto(Role.Default, Pause(SpeechGather) + "\n" + Speech("SL01-1", "SL01-2", "SL01-3", "SL01-4", "SL01-5", "SL01-6"), 1),
            Cue(State(Role.Default, drunk: DrunkLevel.Drunk)),
            Talk(King, P5, End, StairsTop, "SL01", FromChapter(1), false,
                new[] { "SL01-1", "SL01-2", "SL01-3", "SL01-4", "SL01-5", "SL01-6" }, Set(King, SpeechHeard)));
        Hidden(King, P5, End, "K_Dead", KingsRoom, If(Yes(Queen, Confessed), NotHeard(Inquisitor, OnYourSide)));
        // the game's last speech plays by itself as a conversation, so time stands still for it and it can't run out
        Entry(King, P5, End, "K_S3", StairsTop, If(Yes(Queen, Confessed), Heard(Inquisitor, OnYourSide)),
            Delayed(SpeechGather, Talk(King, P5, End, StairsTop, "SL04", null, true,
                new[] { "SL04-1", "SL04-2", "SL04-3", "SL04-4", "SL04-5", "SL04-6", "SL04-7" }, Set(King, SpeechGood))));
    }

    // the lovers slip out together at half past eight, once their tryst has been said, and are back at nine
    private static Condition[] TrystOut => If(Yes(Knight, TrystDone), From(P2, 30));

    // set a moment after he's gone behind his door, for whoever waits on him being in his room
    private static Spec InRoom(string id) => AutoOnly(id, Pause(0.5f), new[] { Set(King, KingInRoom) });

    private const float SpeechGather = 2f; // seconds after the King arrives before he starts speaking
    private const float KingsWalk = 7f;    // seconds longer he takes to walk over from his room than the Queen does

    private static void QueenDay()
    {
        Entry(Queen, P1, P2, "Q_Throne", QueensThrone, If(FactIs(King, AudienceStep, 0)),
            Timer("Q_Throne", 5f, new[] { "RA01-H1" }, Set(King, AudienceStep, 1)));
        Entry(Queen, P1, P2, "Q_Stay", QueensThrone, null, Starts(EmotionalState.Sad));

        Entry(Queen, P2, P3, "Q_Tryst", UnderGallery, null, Feels(EmotionalState.Happy));
        OutNorthEast(Queen, P2, P3, "Q_TrystOut", TrystOut);

        TalkEntry(Queen, P3, P4, "Q_P3", "RA04", CarpetNorth, null, Hush("RA04-H1"), FromChapter(2),
            new[] { "RA04-Q1", "RA04-Q2", "RA04-Q3", "RA04-J", "RA04-Q4", "RA04-Q5" }, new[]
            {
                // The lovers only dare while the King is sober enough to hear them.
                OnSong(KingKnows, Under(If(Yes(Commander, Distracted)), Set(Queen, Confessing)),
                    Under(If(No(Commander, Distracted)), Set(Queen, HoldBack))),
                Herring(Approved, "RH09"), Herring(OnYourSide, "RH10"), Herring(Forgiveness, "RH11"),
            }, Feels(EmotionalState.Sad), then: "RA04-Z1");
        TalkEntry(Queen, P3, P4, "Q_Hold", "RA04X", CarpetNorth, If(Yes(Queen, HoldBack)), null, null,
            new[] { "RA04-X1", "RA04-X2", "RA04-X3" }, autoStarts: true);
        // A song that landed while the King was still drinking pays off if he is sobered up in time.
        Rule(Queen, P3, P4, If(Yes(Queen, HoldBack), Yes(Commander, Distracted), No(Queen, Confessing)),
            Cue(Set(Queen, Confessing)));
        // Listened to with Q like the other big moments. Not listened to a while after they're there, they say it aloud
        // and it counts once said. Not over by the dance, they've told him as it starts, so he goes to his room at ten:
        // the right song never fails for want of an hour.
        string[] confession = ConfessionLines;
        Spec[] Confession() => new[]
        {
            State(King, EmotionalState.Happy, DrunkLevel.Sober), State(Queen, EmotionalState.Happy),
            State(Knight, EmotionalState.Happy), Set(Queen, Confessed),
        };
        Rule(Queen, P4, End, If(Yes(Queen, Confessing), No(Queen, Confessed)), Cue(Confession()));
        Entry(Queen, P3, P5, "Q_ConfessAloud", ByKing, If(Yes(Queen, Confessing), No(Queen, Confessed), Yes(King, ConfessDue)),
            Staged(Queen, P3, P5, ByKing, "RA05_Aloud", confession, AtBubblePace, 0f, false, Confession()));
        Entry(Queen, P3, P5, "Q_Confess", ByKing, If(Yes(Queen, Confessing), No(Queen, Confessed)),
            Hush("RA05-H1"), Talk(Queen, P3, P5, ByKing, "RA05", null, false, confession, Confession()));
        Entry(Queen, P3, P4, "Q_After", ByKing, If(Yes(Queen, Confessed)));
        // chapter 2, the King killed: she dances on a little (K_Killed counts it), goes in to him, and comes out at eleven to
        // tell the court
        ToKingsRoom(Queen, P4, P5, "Q_FindsKing",
            If(Yes(Queen, Confessed), NotHeard(Inquisitor, OnYourSide), Yes(Inquisitor, KingKilled), Yes(Queen, GoesToKing)));

        // Phase 5: the end of the speech. She cuts in as soon as it has been listened to, else once the King has said it
        // all. Her wait starts when she gets there, ahead of him: the rest of his walk, his beat and his lines.
        float speech = Pick("SL01-1", "SL01-2", "SL01-3", "SL01-4", "SL01-5", "SL01-6").Sum(line => BubbleSeconds(line.text));
        Entry(Queen, P5, End, "Q_CutIn", ByKing, null,
            After("Q_CutIn", KingsWalk + SpeechGather + speech, new[] { "SL01-7" }, Set(Queen, SentHome)));
        Entry(Queen, P5, End, "Q_CutInNow", ByKing, If(Yes(King, SpeechHeard)),
            After("Q_CutInNow", 0f, new[] { "SL01-7" }, Set(Queen, SentHome)));
        TalkEntry(Queen, P5, End, "Q_S2", "SL02", ByKing, If(Yes(Queen, Confessed), NotHeard(Inquisitor, OnYourSide)),
            Auto(Role.Default, Speech("SL02-1", "SL02-2", "SL02-3"), 1), FromChapter(1),
            new[] { "SL02-1", "SL02-2", "SL02-3", "SL02-4" }, new[] { Set(Knight, DeathAnnounced) });
        Entry(Queen, P5, End, "Q_S3", ByKing, If(Yes(Queen, Confessed), Heard(Inquisitor, OnYourSide)));

        // What she calls out when the dance and the speech begin. An Hour doesn't limit chatter, so a Fact switches it on.
        Rule(Queen, P4, P5, null, Cue(Set(Queen, DanceCalled)));
        Rule(Queen, P5, End, null, Cue(Set(Queen, SpeechCalled)));
        void Calls(string line, params Condition[] when) => Rule(Queen, P1, End, when,
            Auto(Role.Default, Spoken(line), 1, AutoSayMode.Reply, ChatterStart.Whenever));
        Calls("DN01-1", Yes(Queen, DanceCalled));
        Calls("RA08-1", Yes(Queen, DanceCalled), No(Queen, Confessed));
        Calls("SP01-1", Yes(Queen, SpeechCalled), No(Queen, Confessed));
        Calls("SP01-1", Yes(Queen, SpeechCalled), Yes(Queen, Confessed), Heard(Inquisitor, OnYourSide));
        Calls("SP02-1", Yes(Queen, SpeechCalled), Yes(Queen, Confessed), NotHeard(Inquisitor, OnYourSide));
    }

    private static void KnightDay()
    {
        Entry(Knight, P2, P3, "Kn_Tryst", Beside(UnderGallery), null,
            Scene(Knight, P2, P3, null, "RA02", new[] { "RA02-1", "RA02-2", "RA02-3", "RA02-4", "RA02-5" }, 0f, Set(Knight, TrystDone)),
            Feels(EmotionalState.Happy));
        OutNorthEast(Knight, P2, P3, "Kn_TrystOut", TrystOut);

        Entry(Knight, P3, P4, "Kn_P3", Beside(CarpetNorth), null,
            Timer("Kn_P3", 35f, new[] { "RA04-H2" }, Set(Knight, RestStep, 1)), Feels(EmotionalState.Sad));
        // waiting with the Queen to be heard; if the jester doesn't come a while after he's there, they say it aloud
        // (Q_ConfessAloud). On the Knight, since the King's sober evening outranks his own waiting entry.
        Entry(Knight, P3, P5, "Kn_Confess", Beside(ByKing), If(Yes(Queen, Confessing), No(Queen, Confessed)),
            Timer("Kn_Confess", ConfessGrace, new[] { "RA05-H2" }, Set(King, ConfessDue)));
        Entry(Knight, P3, P4, "Kn_After", Beside(ByKing), If(Yes(Queen, Confessed)));
        // Not once the lovers are on their way to confess, which has the King stay up to hear it.
        Entry(Knight, P3, P4, "Kn_Rest", Beside(ByKing),
            If(FactIs(Knight, RestStep, 1), No(Commander, Distracted), No(Queen, Confessing)),
            Scene(Knight, P3, P4, null, "RA07", new[] { "RA07-1", "RA07-2", "RA07-3", "RA07-4" }, 0f,
                Set(King, KingRests), Set(Knight, RestStep, 2)));
        Entry(Knight, P3, P4, "Kn_RestSober", Beside(ByKing),
            If(FactIs(Knight, RestStep, 1), Yes(Commander, Distracted), No(Queen, Confessing)),
            Scene(Knight, P3, P4, null, "RA06", new[] { "RA06-1", "RA06-2" }, 0f, Set(King, KingRests), Set(Knight, RestStep, 2)));
        ToKingsRoom(Knight, P3, P4, "Kn_ToRoom", If(FactIs(Knight, RestStep, 2)));

        ToKingsRoom(Knight, P4, P5, "Kn_Guard", null);

        TalkEntry(Knight, P5, End, "Kn_Speech", "CK04B", Beside(ByKing), null, Under(If(InChapter(3)), Hush("CK04B-H1")),
            If(InChapter(3)), new[] { "CK04B-Q1", "CK04B-Q2", "CK04B-J" }, then: "CK04B-Z1");
        Entry(Knight, P5, End, "Kn_S2", Beside(ByKing), If(Yes(Queen, Confessed), NotHeard(Inquisitor, OnYourSide)),
            After("Kn_S2", 25f, new[] { "SL02-4" }, Set(Knight, DeathAnnounced)));
        Entry(Knight, P5, End, "Kn_S2Done", Beside(ByKing),
            If(Yes(Queen, Confessed), NotHeard(Inquisitor, OnYourSide), Yes(Knight, DeathAnnounced)));
        Entry(Knight, P5, End, "Kn_S3", Beside(ByKing), If(Yes(Queen, Confessed), Heard(Inquisitor, OnYourSide)));
    }

    private static void PrincessDay()
    {
        Entry(Princess, P1, P2, "Prn_Wait", Beside(SouthTable), null, Starts(EmotionalState.Happy));
        Entry(Princess, P2, P4, "Prn_Day", Beside(SouthTable), null);
        // From chapter 3 she has noticed something about the Inquisitor, for whoever listens once she's left to herself.
        Entry(Princess, P1, P4, "Prn_Aside3", Beside(SouthTable), If(InChapter(3), AtLeast(Knight, Confession, 1)),
            Heedful(Princess, P1, P4, Beside(SouthTable), "CK01", null, null, false, new[] { "CK01-Q2", "CK01-Q3" }, null,
                "CK01-Z1"));
    }

    private static void DuchessDay()
    {
        string[] boast = { "CB06-Q1", "CB06-Q2", "CB06-Q3", "CB06-J", "CB06-Q4", "CB06-Q5", "CB06-Q6", "CB06-Q7" };

        Entry(Duchess, P1, P4, "D_Free", NorthTableRight, If(Yes(Commander, Distracted)), Feels(EmotionalState.Happy));
        Entry(Duchess, P1, P4, "D_Pitched", NorthTableRight, If(Yes(Commander, ToPriest)), Feels(EmotionalState.Happy));
        // Caught out, he can be sent to the Priest with the church song, or still won over by Forgiveness+.
        TalkEntry(Duchess, P1, P4, "D_Caught", "CB09", NorthTableLeft,
            If(Heard(Duchess, NoMoney), No(Commander, Distracted), No(Commander, ToPriest)),
            Hush("CB09-H1", "CB09-H2"), FromChapter(1).Append(AtLeast(Commander, CaughtStep, 3)).ToArray(),
            new[] { "CB09-Q1", "CB09-Q2", "CB09-Q3", "CB09-Q4", "CB09-Q5" },
            new[] { SendsToPriest(), WinsOver() }, then: "CB09-Z1");
        // From chapter 1 she is waiting at the Commander's table from the start of the day, and once he gets there he
        // boasts to her until the right song lands on his last bubble, however long that takes, up to the dance. The
        // church song only works once he's caught out (D_Caught); here it's as wrong as the others.
        Spec Landed(Song song, params Spec[] reactions) =>
            OnSong(song, reactions.Append(Set(Commander, BoastAnswered)).ToArray());
        TalkEntry(Duchess, P1, P4, "D_Boast", "CB06", NorthTableLeft,
            If(NotChapter(0), No(Commander, Distracted), NotHeard(Duchess, NoMoney)),
            Hush("CB06-H2"), FromChapter(1), boast, new[]
            {
                Landed(NoMoney, All(Replies("CB09-R1"), State(Commander, EmotionalState.Sad))),
                WinsOver(Set(Commander, BoastAnswered)),
                Herring(Approved, "RH01", "RH01_2"), Herring(Girlfriend, "RH02"), Herring(ChurchMoney, "RH03"),
            }, Feels(EmotionalState.Neutral), then: "CB06-Z1");
    }

    // "The church is money" sung to the caught-out Commander, at whatever hour: he leaves to pitch the Priest, which
    // solves chapter 1.
    private static Spec SendsToPriest() => OnSong(ChurchMoney, All(Replies("CB12-R1", "CB12-R2"),
        State(Commander, EmotionalState.Happy), Set(Devil, PriestSolved), Set(Commander, ToPriest)));

    // Forgiveness+ sung to the Commander: he forgets the wine for good.
    private static Spec WinsOver(params Spec[] more) => OnSong(Forgiveness, All(Replies("CB13-1", "CB13-2", "CB13-3"),
        more.Append(State(Commander, EmotionalState.Happy)).Append(Set(Commander, Distracted)).ToArray()));

    private static void CommanderDay()
    {
        Entry(Commander, P1, P2, "C_Wait", ByKing, null, Starts(EmotionalState.Happy));
        Entry(Commander, P1, P2, "C_Aud", BelowStairs, If(FactIs(King, AudienceStep, 3)),
            Timer("C_Aud", 7f, new[] { "CB04-H1" }, Set(King, AudienceStep, 4)));

        // Boasting at the table, deaf to the calls for wine until a song lands on the boast.
        Condition[] boasting = If(AtLeast(King, AudienceStep, 4), No(Commander, Distracted), No(Commander, BoastAnswered));
        Spec Brags() => Hush("CB06-H1", "CB09-H1", "CB06-H3");
        Entry(Commander, P1, P4, "C_Boasting", Beside(NorthTableLeft), boasting, Brags());
        // From chapter 3 he has something to shout across the room at the Inquisitor first.
        Entry(Commander, P1, P4, "C_Boasting_Ch3", Beside(NorthTableLeft), boasting.Prepend(InChapter(3)).ToArray(), Brags(),
            Auto(Role.Default, Spoken("CK02-1"), 1, AutoSayMode.Reply),
            Ready(Commander)(Auto(Inquisitor, Pause(Pick("CK02-1").Sum(line => Seconds(line.text))) + "\n" + Spoken("CK02-2"), 1, AutoSayMode.Reply,
                ChatterStart.Whenever)));

        // Caught out by "the kingdom has no money": he thinks it over, takes the King one more cup, and only back at the
        // table wonders where the money could come from, which opens the Duchess's talk and its church song (CB09).
        // Counted apart from the wine rounds, since the song can land on any of them. Added first, so it wins ties.
        Condition[] caught = If(Yes(Commander, BoastAnswered), Heard(Duchess, NoMoney), No(Commander, Distracted), No(Commander, ToPriest));
        Condition[] Caught(float step) => caught.Append(FactIs(Commander, CaughtStep, step)).ToArray();
        Entry(Commander, P1, P4, "C_Think", Beside(NorthTableLeft), Caught(0),
            AutoOnly("C_Think", Pause(Reply) + "\n" + Spoken("CB09-A1", "CB09-A2"), new[] { Set(Commander, CaughtStep, 1) }));
        Entry(Commander, P1, P4, "C_Wine", ByKing, Caught(1), After("C_Wine", 0f, new[] { "CB09-A3" }, Set(Commander, CaughtStep, 2)));
        Entry(Commander, P1, P4, "C_Wonder", Beside(NorthTableLeft), Caught(2),
            AutoOnly("C_Wonder", Spoken("CB09-A4", "CB09-A5"), new[] { Set(Commander, CaughtStep, 3) }));

        // After the song he answers them again, between stays at the table. Each wait only fires once a day, so the rounds
        // are unrolled.
        for (int round = 0; round < WineRounds; round++)
        {
            bool even = round % 2 == 0;
            Entry(Commander, P1, P4, $"C_Table_{round}", Beside(NorthTableLeft),
                If(Yes(Commander, BoastAnswered), FactIs(Commander, WineStep, 2 * round), No(Commander, Distracted),
                    No(Commander, ToPriest)),
                Timer($"C_Table_{round}", 15f, new[] { "CB06-H1", "CB09-H1", "CB06-H3" },
                    new[] { Get(even ? "CB05-2" : "CB05-6").text }, Set(Commander, WineStep, 2 * round + 1)));
            Entry(Commander, P1, P4, $"C_Run_{round}", ByKing,
                If(Yes(Commander, BoastAnswered), FactIs(Commander, WineStep, 2 * round + 1), No(Commander, Distracted),
                    No(Commander, ToPriest)),
                After($"C_Run_{round}", 0f, new[] { even ? "CB05-4" : "CB05-8" }, Set(Commander, WineStep, 2 * round + 2)));
        }

        Entry(Commander, P1, P4, "C_Priest", Beside(Gallery), If(Yes(Commander, Distracted)));
        Entry(Commander, P2, P4, "C_Idle", ByKing, null);

        // Off to pitch the Priest, whenever he is sent; at the ball it takes him out of the dance.
        Entry(Commander, P1, P5, "C_Pitch", Beside(Gallery), If(Yes(Commander, ToPriest)), Hush("CB12-H1"),
            Cue(State(Role.Default, activity: Activity.None)));
    }

    private static void PriestDay()
    {
        Entry(Priest, P1, P2, "Pr_Wait", BelowStairs, null);
        Entry(Priest, P1, P2, "Pr_Aud", BelowStairs, If(FactIs(King, AudienceStep, 1)),
            Timer("Pr_Aud", 5f, new[] { "CB01-H1" }, Set(King, AudienceStep, 2)));
        Entry(Priest, P1, P2, "Pr_Sulk", Gallery, If(AtLeast(King, AudienceStep, 2), No(Commander, ToPriest)),
            Sulking(P1, P2, Gallery).Prepend(Sad()).ToArray());
        Entry(Priest, P2, P4, "Pr_SulkDay", Gallery, null, Sulking(P2, P4, Gallery).Prepend(Sad()).ToArray());

        // The pitch, whenever the Commander is sent over.
        TalkEntry(Priest, P1, P5, "Pr_Pitch", "CB12", Gallery, If(Yes(Commander, ToPriest)), Hush("CB12-H2"), FromChapter(1),
            new[] { "CB12-Q1", "CB12-Q2", "CB12-Q3", "CB12-Q4", "CB12-Q5", "CB12-Q6", "CB12-Q7", "CB12-Q8", "CB12-Q9" },
            cue: Under(If(Ready(Role.Default)), Cue(State(Role.Default, EmotionalState.Happy, activity: Activity.None))),
            then: "CB12-Z1");

        Spec Sad() => Under(If(No(Commander, Distracted)), Feels(EmotionalState.Sad));
    }

    private static readonly string[] s_Sulk = { "CB02-Q1", "CB02-Q2", "CB02-Q3", "CB02-Q4", "CB02-Q5" };

    // The Priest missing a full church: muttering, and saying why to whoever listens.
    private static Spec[] Sulking(int from, int to, string spot) => Heedful(Priest, from, to, spot, "CB02",
        Hush("CB02-H1", "CB02-H2"), FromChapter(1).Append(No(Devil, PriestSolved)).ToArray(), false, s_Sulk, null, "CB02-Z1");

    private static void ChancellorDay()
    {
        Entry(Chancellor, P1, P2, "Ch_Wait", Waiting, null);
        Entry(Chancellor, P1, P2, "Ch_Aud", BelowStairs, If(FactIs(King, AudienceStep, 2)),
            Timer("Ch_Aud", 5f, new[] { "CB03-H2" }, Set(King, AudienceStep, 3)));
        Entry(Chancellor, P1, P2, "Ch_Plan", Beside(TreasurerSpot), If(AtLeast(King, AudienceStep, 3)), Hush("CB07-H1"),
            Feels(EmotionalState.Happy));

        Entry(Chancellor, P2, P3, "Ch_Pitch", Beside(BelowStairs), null);
        Entry(Chancellor, P2, P3, "Ch_Complain", Beside(TreasurerSpot), If(Yes(King, PitchDone)), Hush("CB10-H2"),
            Feels(EmotionalState.Sad));
        Entry(Chancellor, P3, P4, "Ch_P3", Beside(TreasurerSpot), null, Hush("CB10-H2"));
    }

    // Her complaint, and what the King's "yes" to the Commander does to it.
    private static Spec[] Complaint() => new[]
    {
        OnSong(Approved, State(Treasurer, EmotionalState.Angry)),
        Herring(NoMoney, "RH05"), Herring(ChurchMoney, "RH06"),
    };

    private static readonly string[] s_Vents = { "CB10-R1", "CB10-R2", "CB10-R3", "CB10-R4", "CB10-R5" };

    private static void TreasurerDay()
    {
        // Once the King's "yes" to the Commander reaches her, she says what she really thinks, where she is.
        void Vents(int from, int to, string suffix) =>
            TalkEntry(Treasurer, from, to, "T_Vents" + suffix, "CB10R", TreasurerSpot, If(Heard(Treasurer, Approved)), null,
                null, s_Vents, autoStarts: true);

        TalkEntry(Treasurer, P1, P2, "T_Plan", "CB07", TreasurerSpot, null, Hush("CB07-H2"), FromChapter(1),
            new[] { "CB07-Q1", "CB07-Q2", "CB07-Q3", "CB07-Q4", "CB07-Q5", "CB07-Q6", "CB07-Q7", "CB07-Q8" },
            cue: Feels(EmotionalState.Happy), then: "CB07-Z1");

        Vents(P2, P3, "");
        TalkEntry(Treasurer, P2, P3, "T_Pitch", "CB08", BelowStairs, If(No(Commander, Distracted), No(King, PitchDone)),
            Hush("CB08-H1"), FromChapter(1),
            new[] { "CB08-Q1", "CB08-J", "CB08-Q2", "CB08-Q3", "CB08-Q4", "CB08-Q5", "CB08-Q6", "CB08-Q7", "CB08-Q8", "CB08-Q9" },
            new[] { Set(King, PitchDone) });
        TalkEntry(Treasurer, P2, P3, "T_PitchOK", "CB08B", BelowStairs, If(Yes(Commander, Distracted)), Hush("CB08B-H2"), FromChapter(1),
            new[] { "CB08B-Q1", "CB08B-Q2", "CB08B-Q3", "CB08B-Q4", "CB08B-Q5", "CB08B-Q6", "CB08B-Q7" },
            cue: Feels(EmotionalState.Happy), then: "CB08B-Z1");
        TalkEntry(Treasurer, P2, P3, "T_Complain", "CB10", TreasurerSpot, If(Yes(King, PitchDone), NotHeard(Treasurer, Approved)),
            Hush("CB10-H1"), FromChapter(1), new[] { "CB10-Q1", "CB10-Q2", "CB10-Q3", "CB10-Q4", "CB10-J", "CB10-Q6" },
            Complaint(), Feels(EmotionalState.Angry), then: "CB10-Z1");

        Vents(P3, P4, "_P3");
        // "He'd approve anything you slurred nicely" only fits while the King is still drinking.
        TalkEntry(Treasurer, P3, P4, "T_P3", "CB10_P3", TreasurerSpot, null, Hush("CB10-H1"),
            FromChapter(1).Append(No(Commander, Distracted)).ToArray(), new[] { "CB10-Q5", "CB10-Q6" }, Complaint(),
            then: "CB10-Z2");
    }

    private static void InquisitorDay()
    {
        Entry(Inquisitor, P1, P4, "I_Statue", Statue, null, Heedful(Inquisitor, P1, P4, Statue, "CK03",
            Hush("CK03-H1", "CK03-H2"), If(InChapter(3)), false, new[] { "CK03-Q1", "CK03-Q2", "CK03-Q3", "CK03-Q4" },
            new[] { Set(Devil, PlotKnown) }, "CK03-Z1").Append(Starts(EmotionalState.Neutral)).ToArray());

        // At the King's door during the dance. After a while the Knight answers it, unless he is out dancing.
        Spec Muttering(string last) => Auto(Role.Default, TimerLines(40f, new[] { "CK05-H1" }, new[] { Get(last).text }), 1);
        Spec Knocks() => Ready(Inquisitor)(Auto(Knight, Pause(35f) + "\n" + Spoken("CK04-1"), 1, AutoSayMode.Reply, ChatterStart.Whenever));
        Spec Doubt() => Talk(Inquisitor, P4, P5, SouthDoor, "CK05", If(InChapter(3)), false,
            new[] { "CK05-Q1", "CK05-Q2", "CK05-Q3", "CK05-Q4" },
            OnSong(OnYourSide, State(Inquisitor, EmotionalState.Neutral)),
            Herring(Forgiveness, "RH12"), Herring(NoMoney, "RH13"), Herring(KingKnows, "RH14"),
            Set(Inquisitor, Fact("Story_Heard_CK05", FactType.Bool)));
        // Heard but not answered: he brushes the jester off once, then goes on.
        Spec BrushOff() => Under(If(Yes(Inquisitor, Fact("Story_Heard_CK05", FactType.Bool))),
            Auto(Role.Default, Spoken("CK05-Z1"), 1, AutoSayMode.Reply, ChatterStart.Whenever));

        // he sets off for the door a few seconds after ten, so he follows the King and the Knight instead of leading them
        void AtDoor(string id, Condition[] when, params Spec[] body) =>
            AddEntry(Inquisitor, P4, P5, id, SouthDoor, when, true, null, body, wait: FollowsKing);

        // With the lovers still waiting to be heard by the King, the Knight isn't behind the door to answer it.
        // no confession: he's set on the door and won't be talked to, so he can't be swayed (CK05 is for I_DoorFree)
        AtDoor("I_Door", null,
            Under(If(No(Queen, Confessing)), Muttering("CK04-2")), Under(If(Yes(Queen, Confessing)), Muttering("SD5-1")),
            Under(If(No(Queen, Confessing)), Knocks()));
        // nobody guards the door (chapter 2): he waits by his statue until the King is in his room, goes to the door after
        // him, says a few words and goes in; once it's done he joins the round (see Dance), and a while after the Queen
        // goes to the King and finds him (Q_FindsKing)
        Condition[] murder = If(Yes(Queen, Confessed), NotHeard(Inquisitor, OnYourSide));
        Condition[] Then(params Condition[] more) => murder.Concat(more).ToArray();
        Entry(Inquisitor, P4, P5, "I_Lurk", Statue, Then(No(King, KingInRoom)));
        AtDoor("I_DoorOpen", Then(Yes(King, KingInRoom)),
            AutoOnly("I_DoorOpen", TimerLines(5f, new[] { "CK05-H1" }, Get("SD5-1").text), new[] { Set(Inquisitor, WentIn) }));
        ToKingsRoom(Inquisitor, P4, P5, "I_GoIn", Then(Yes(King, KingInRoom), Yes(Inquisitor, WentIn)),
            AutoOnly("I_GoIn", Pause(InsideSeconds), new[] { Set(Inquisitor, KingKilled) }));
        AtDoor("I_DoorFree", If(InChapter(3), Yes(Queen, Confessed), NotHeard(Inquisitor, OnYourSide)), Muttering("SD5-1"), Doubt(), BrushOff());
        TalkEntry(Inquisitor, P4, P5, "I_Swayed", "CK05R", SouthDoor, If(Heard(Inquisitor, OnYourSide)), null, null,
            new[] { "CK05-R1", "CK05-R2", "CK05-R3" }, autoStarts: true);
    }

    // Phase 4. Everyone but the King and the Inquisitor goes round: each dances a few seconds on a spot, then all move
    // one spot on, three spots one way and three back, so neighbours stay neighbours and can still be listened to.
    // Whoever is troubled walks the round looking sad instead of hopping to it. The Red Baron, out of sight, calls it.
    private static void Dance()
    {
        int[] steps = { 1, 2, 3, 2, 1, 0, 1, 2, 3, 2, 1 };
        Spec[] calls = steps.Select((step, i) => Delayed(i == 0 ? 8f : 5f, Set(Baron, DanceStep, step))).ToArray();
        Hidden(Baron, P4, P5, "RB_Dance", DevilSpot, If(NotChapter(0)), AutoOnly("RB_Dance", Pause(0.1f), calls));

        // One entry for each of the four spots a dancer visits. Seats keep talk partners side by side.
        void Dancer(Role role, int seat, string id, Condition[] when, params Spec[] body)
        {
            for (int step = 0; step <= steps.Max(); step++)
                Entry(role, P4, P5, $"{id}_{step + 1}", RingSpot(seat + step),
                    (when ?? System.Array.Empty<Condition>()).Append(FactIs(Baron, DanceStep, step)).ToArray(), body);
        }
        // A dancer to listen to: the talk's fragments, then the line muttered once it has been heard.
        void Talker(Role role, int seat, string id, string talk, Condition[] when, Spec hushed, Condition[] gate,
            string[] lines, string then, Spec[] after = null, bool autoStarts = false)
        {
            for (int step = 0; step <= steps.Max(); step++)
                Entry(role, P4, P5, $"{id}_{step + 1}", RingSpot(seat + step),
                    (when ?? System.Array.Empty<Condition>()).Append(FactIs(Baron, DanceStep, step)).ToArray(),
                    Heedful(role, P4, P5, RingSpot(seat + step), talk, hushed, gate, autoStarts, lines, after, then));
        }
        // How a dancer takes it, set when it starts to apply. Nobody hops to it before reaching the round.
        void Hops(Role role, EmotionalState emotion, params Condition[] when) =>
            Rule(role, P4, P5, when, Dances(emotion));
        void Trudges(Role role, EmotionalState emotion, params Condition[] when) =>
            Rule(role, P4, P5, when, Cue(State(Role.Default, emotion, activity: Activity.None)));

        // forgiveness+ sung, in any chapter: the sober evening's talks, and none of the drinking ones with songs to answer;
        // only the lovers wait on the confession
        Condition sober = Yes(Commander, Distracted), blessed = Yes(Queen, Confessed);
        Condition drinking = No(Commander, Distracted), unblessed = No(Queen, Confessed);

        // Queen and Knight. Until the King knows, she dances alone and he guards the door.
        Dancer(Queen, 0, "Q_Solo", null);
        Talker(Queen, 0, "Q_Dance", "SD1", If(blessed), Hush("SD1-H2"), null,
            new[] { "SD1-Q1", "SD1-Q2", "SD1-Q3", "SD1-Q4", "SD1-Q5", "SD1-Q6", "SD1-J" }, "SD1-Z1");
        Dancer(Knight, 1, "Kn_Dance", If(blessed), Hush("SD1-H1"));
        Trudges(Queen, EmotionalState.Sad, unblessed);
        Hops(Queen, EmotionalState.Happy, blessed);
        Hops(Knight, EmotionalState.Happy, blessed);

        // Chancellor and Treasurer: glum unless the King can still be reached.
        Dancer(Chancellor, 2, "Ch_Dance", null);
        Dancer(Chancellor, 2, "Ch_Reform", If(sober, NotHeard(Treasurer, Approved)), Hush("SD2-H2"));
        Talker(Treasurer, 3, "T_Vents_P4", "CB10R", If(Heard(Treasurer, Approved)), null, null, s_Vents, null,
            autoStarts: true);
        Talker(Treasurer, 3, "T_Dance", "CB10B", null, Hush("CB10B-H1"), FromChapter(1), new[] { "CB10B-Q1", "CB10B-Q2" },
            "CB10B-Z1", new[] { OnSong(Approved, State(Treasurer, EmotionalState.Angry)) });
        Talker(Treasurer, 3, "T_Reform", "SD2", If(sober, NotHeard(Treasurer, Approved)), Hush("SD2-H1"), null,
            new[] { "SD2-Q1", "SD2-Q2", "SD2-Q3", "SD2-J" }, "SD2-Z1");
        Trudges(Chancellor, EmotionalState.Sad, drinking, unblessed);
        Hops(Chancellor, EmotionalState.Happy, sober);
        Hops(Chancellor, EmotionalState.Happy, blessed);
        Trudges(Treasurer, EmotionalState.Angry, Heard(Treasurer, Approved));
        Trudges(Treasurer, EmotionalState.Sad, drinking, unblessed, NotHeard(Treasurer, Approved));
        Hops(Treasurer, EmotionalState.Happy, sober, NotHeard(Treasurer, Approved));
        Hops(Treasurer, EmotionalState.Happy, blessed, NotHeard(Treasurer, Approved));

        // Priest and Commander, until they leave the round for the pitch.
        Condition notPitching = No(Commander, ToPriest);
        Talker(Priest, 4, "Pr_DanceSulk", "CB02", If(notPitching), Hush("CB02-H1", "CB02-H2"),
            FromChapter(1).Append(No(Devil, PriestSolved)).ToArray(), s_Sulk, "CB02-Z1");
        Talker(Priest, 4, "Pr_Party", "SD3", If(sober, notPitching), Hush("SD3-H1"), null,
            new[] { "SD3-Q1", "SD3-Q2", "SD3-Q3", "SD3-J" }, "SD3-Z1");
        Dancer(Commander, 5, "C_Dance", If(notPitching), Hush("CB11-H1"));
        Dancer(Commander, 5, "C_DanceCaught", If(Heard(Duchess, NoMoney), notPitching, drinking), Hush("CB11-H2"));
        Dancer(Commander, 5, "C_Party", If(sober, notPitching));
        Trudges(Priest, EmotionalState.Sad, drinking, unblessed, notPitching);
        Hops(Priest, EmotionalState.Happy, sober, notPitching);
        Hops(Priest, EmotionalState.Happy, blessed, notPitching);
        Hops(Commander, EmotionalState.Happy, NotHeard(Duchess, NoMoney), notPitching);
        Trudges(Commander, EmotionalState.Sad, Heard(Duchess, NoMoney), notPitching, drinking);
        Hops(Commander, EmotionalState.Happy, sober, notPitching);

        // Duchess and Princess, the gossips. Once the Commander leaves the Duchess has nobody to talk about him with.
        Talker(Duchess, 6, "D_Dance", "CB11", null, null, FromChapter(1), new[] { "CB11-Q1", "CB11-J", "CB11-Q2" }, "CB11-Z1",
            new[]
            {
                OnSong(NoMoney, All(Replies("CB09-R1"), State(Commander, EmotionalState.Sad))),
                Herring(Approved, "RH07"), Herring(Forgiveness, "RH15"),
            });
        Talker(Duchess, 6, "D_DanceCaught", "CB11_Caught", If(Heard(Duchess, NoMoney), drinking), null, FromChapter(1),
            new[] { "CB11-Q3", "CB11-Q4", "CB11-Q5" }, "CB11-Z2",
            new[] { SendsToPriest(), Herring(Approved, "RH07"), Herring(Forgiveness, "RH15") });
        Dancer(Duchess, 6, "D_Doors", If(sober), Hush("SD4-H1"));
        Dancer(Duchess, 6, "D_DanceAlone", null);
        Dancer(Princess, 7, "Prn_P4", null);
        Talker(Princess, 7, "Prn_Doors", "SD4", If(sober), null, null, new[] { "SD4-Q1", "SD4-Q2", "SD4-Q3", "SD4-J" },
            "SD4-Z1");
        Hops(Duchess, EmotionalState.NoValue);
        Hops(Princess, EmotionalState.Neutral);

        // chapter 2, the King killed: the Inquisitor comes back out and takes the ninth seat, going round with the others
        Condition[] killed = If(blessed, NotHeard(Inquisitor, OnYourSide), Yes(King, KingInRoom), Yes(Inquisitor, WentIn), Yes(Inquisitor, KingKilled));
        Dancer(Inquisitor, 8, "I_JoinsDance", killed);
        Hops(Inquisitor, EmotionalState.NoValue, killed);
    }

    // Phase 5: the court gathers below the throne, muttering about what it hears; Q gets each one's whole opinion.
    // There is a drunk speech (D), a death announced (X) and the speech as it was meant to be (G).
    private static void SpeechCrowd()
    {
        var crowd = new (Role Role, string Short)[]
        {
            (Princess, "Prn"), (Duchess, "Du"), (Commander, "Co"), (Priest, "Pri"), (Chancellor, "Ch"), (Treasurer, "Tr"),
            (Inquisitor, "Inq"),
        };
        Condition[] death = If(Yes(Queen, Confessed), NotHeard(Inquisitor, OnYourSide));
        Condition[] good = If(Yes(Queen, Confessed), Heard(Inquisitor, OnYourSide));
        for (int i = 0; i < crowd.Length; i++)
        {
            (Role role, string who) = crowd[i];
            string spot = CrowdSpot(i + 1);
            // over: their full say opens then; muttering waits too unless it's about what they hear as it goes
            void Take(string outcome, Condition[] when, bool muttersAfter, Condition over)
            {
                string talk = $"SP{outcome}-{who}";
                Spec mutter = Hush($"{talk}-H1");
                Entry(role, P5, End, $"{who}_Speech{outcome}", spot, when, muttersAfter ? Under(If(over), mutter) : mutter,
                    Talk(role, P5, End, spot, talk, FromChapter(1).Append(over).ToArray(), false, new[] { $"{talk}-Q1", $"{talk}-Q2" }));
            }
            Take("D", null, false, Yes(Queen, SentHome));     // over when the Queen cuts in
            Take("G", good, true, Yes(King, SpeechGood));     // a conversation, heard all at once
            // The one who didn't come to listen isn't missed by chance: he is back at his statue.
            if (role == Inquisitor) Entry(role, P5, End, "Inq_SpeechX", Statue, death, Hush("SPX-Inq-H2"));
            else Take("X", death, false, Yes(Knight, DeathAnnounced)); // over once the Queen's news is out
        }
    }

    // Emotions that follow from what has happened, whatever the character is doing.
    private static void Moods()
    {
        Condition[] kingSober = If(Yes(Commander, Distracted));
        Rule(King, P1, End, kingSober, Cue(State(Role.Default, EmotionalState.Neutral, DrunkLevel.Sober)));
        Rule(Priest, P1, P4, If(Yes(Commander, Distracted)), Cue(State(Role.Default, EmotionalState.Happy)));
        Rule(Chancellor, P2, P3, If(Yes(Commander, Distracted)), Cue(State(Role.Default, EmotionalState.Happy)));
        Rule(Inquisitor, P3, P5, null, Cue(State(Role.Default, EmotionalState.Angry)));

        // The speech: the music stops, then the room shows how the day ended.
        foreach (Role role in new[] { Queen, Knight, Princess, Duchess, Commander, Priest, Chancellor, Treasurer, Inquisitor })
            Rule(role, P5, End, null, Cue(State(Role.Default, activity: Activity.None)));
        foreach (Role role in new[] { King, Queen, Knight, Chancellor, Treasurer, Priest })
        {
            if (role != King)
                Rule(role, P5, End, If(Yes(Queen, Confessed), NotHeard(Inquisitor, OnYourSide)),
                    Cue(State(Role.Default, EmotionalState.Sad)));
            Rule(role, P5, End, If(Yes(Queen, Confessed), Heard(Inquisitor, OnYourSide)),
                Cue(State(Role.Default, EmotionalState.Happy, role == King ? DrunkLevel.Sober : DrunkLevel.NoValue)));
        }
    }
}
