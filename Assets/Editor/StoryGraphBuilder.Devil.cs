using System.Collections.Generic;
using System.Linq;
using Unity.Behavior;
using static RuleGraphBuilder;

// The Red Baron's arrival and the Devil's scenes. The Devil keeps its state across cycles, so its storyline is the
// chapter, and what's said once is said once in the whole game. Each scene starts by itself once its conditions hold and
// the player is free, wherever the player is. For scenes, first-time tips and the end of a day he appears beside the
// jester, on a Schedule Entry that holds while the scene is due; his reminders are bare bubbles.
internal static partial class StoryGraphBuilder
{
    private const float k_Transform = 1.2f; // for the Red Baron to turn into the Devil
    // A point carried by the jester: where the Devil appears.
    internal const string DevilBeside = "Story_Devil_Beside";
    // Where the Devil heads off a jester who walked away from the Red Baron: the nearest of these, else beside the jester.
    internal static readonly string[] AmbushSpots = { "Story_Ambush_Hall", "Story_Ambush_North", "Story_Ambush_South" };

    private static void DevilStory()
    {
        // The Red Baron walks over from the hall to greet the jester at the entrance and speaks, then the Devil is the
        // one standing there. A jester who walks off before it's over leaves him no time to: he is gone at once.
        Hidden(Baron, P1, End, "RB_Gone", DevilSpot, null);
        AddEntry(Baron, P1, End, "RB_Approach", DevilSpot, If(InChapter(0), No(Devil, BaronRevealed), No(Devil, Ambushed)), true,
            CarpetCenter, new[]
            {
                Scene(Baron, P1, End, null, "T01_Baron", new[] { "T01-1", "T01-2" }, 0f, Set(Devil, BaronRevealed)),
                Under(If(Ready(Role.Default)), OnAway(4f, Set(Devil, Ambushed))),
            });

        AddEntry(Devil, P1, End, "Dev_Default", null, null, false, PlayerSpot,
            new[] { Node<SetInitialStateAction>(Fields(("ToStoryline", Chapter[0]))) });
        Entry(Devil, P1, End, "Dev_Intro", DevilSpot,
            If(InChapter(0), Yes(Devil, BaronRevealed), No(Devil, IntroDone), No(Devil, Ambushed)));

        // the jester on fire, any chapter: a quip once it catches and another once it has burned a while
        Quip("test_devil", "Fire Effect Build", "FX1-1", Set(Role.Default, Fact("Seen Player Build Fire", FactType.Bool)));
        Quip("test_devil_2", "Fire Effect Time", "FX2-1");

        // Tutorial
        Rule(Devil, P1, End, If(InChapter(0), Yes(Devil, BaronRevealed), No(Devil, Ambushed)), DevilTalk(k_Transform, "T01",
            ConversationRepeat.OneShot, new[] { "T01-3", "T01-4", "T01-5" }, Set(Devil, IntroDone)));
        Ambush();
        Moment(P1, End, "T03", If(InChapter(0), Yes(Devil, IntroDone), AtLeast(Knight, Confession, 1)),
            new[] { "T03-1", "T03-2" });
        Ending("0", P1, End, If(InChapter(0), Heard(Princess, Girlfriend), No(Knight, ToldOff)), Ready(Princess),
            If(InChapter(0), Yes(Knight, ToldOff)), KnightAlone, 6f, Princess, SawTellOff);
        Moment(P1, End, "DS1", If(InChapter(0), Yes(Knight, ToldOff)),
            new[] { "DS1-1", "DS1-2" }, SetChapter(1), Restart("Act 1", "Clergy Blues"));
        TutorialRetries();

        // Chapter 1, Clergy Blues
        Moment(P1, P2, "PR1", If(InChapter(1)), new[] { "PR1-1" });
        Ending("1", P5, End, If(InChapter(1), Yes(Devil, PriestSolved), No(Queen, SentHome)), null,
            If(InChapter(1), Yes(Devil, PriestSolved), Yes(Queen, SentHome)), StairsTop, 7f, Queen, SawSpeech);
        // a first chapter's player can feel lost, so he sends them on a little after the speech instead of at midnight,
        // unless midnight comes first
        // no recap of the speech's songs: DS2-S1..S3 stay unused, since the Devil quoting them read as him saying
        // the King's and the Priest's own lines
        string[] ds2 = { "DS2-1", "DS2-2" };
        Condition[] solved = If(InChapter(1), Yes(Devil, PriestSolved), Yes(Queen, SentHome));
        Moment(FirstChapterReactions, P5, End, "DS2", solved, ds2, SetChapter(2), Restart("Act 2", "Affair Royale"));
        Moment(P5, End, "DS2_Close", solved.Append(Closing()).ToArray(), ds2, SetChapter(2), Restart("Act 2", "Affair Royale"));

        // Chapter 2, Royal Affair
        Moment(P3, End, "DS3", If(InChapter(2), Yes(Queen, Confessed)), new[] { "DS3-1", "DS3-2", "DS3-J" });
        Ending("2", P5, End, If(InChapter(2), Yes(Queen, Confessed), No(Knight, DeathAnnounced)), null,
            If(InChapter(2), Yes(Knight, DeathAnnounced)), ByKing, 7f, Queen, SawDeath);
        Moment(P5, End, "DS4", If(InChapter(2), Yes(Knight, DeathAnnounced), Closing()),
            new[] { "DS4-1", "DS4-J", "DS4-2" }, SetChapter(3), Restart("Act 3", "Short Live The King"));

        // Chapter 3, Communist King
        Moment(P1, P2, "PR2", If(InChapter(3)), new[] { "PR2-1" });
        Ending("3", P5, End,
            If(InChapter(3), Yes(Queen, Confessed), Heard(Inquisitor, OnYourSide), No(King, SpeechGood)), null,
            If(InChapter(3), Yes(King, SpeechGood)), StairsTop, 7f, King, SawGoodSpeech);
        Moment(P5, End, "CK06", If(InChapter(3), Yes(King, SpeechGood), Closing()), new[] { "CK06-1" }, SetChapter(4), Win());

        DayEnds();
        DevilGuidance();

        // The day starts over when it's over, until the story is won. An Hour from the day's end holds once the clock
        // shows no more hours.
        Rule(Devil, End, End + 1, If(NotChapter(4)), Cue(Restart()));
    }

    private const float FirstChapterReactions = 10f; // chapter 1: seconds after the speech before the Devil sends the jester back

    // Walked off from the greeting: the Devil heads the jester off and says the same in fewer words.
    private static void Ambush()
    {
        Condition[] due = If(InChapter(0), Yes(Devil, Ambushed), No(Devil, IntroDone));
        IEnumerable<Spec> near = AmbushSpots.Select((spot, i) =>
            Under(If(Near(spot, 3.5f)), PopIn($"Ambush_{i + 1}", P1, End, spot)));
        Rule(Devil, P1, End, due, Node<SequenceComposite>(near.Append(PopIn("Ambush", P1, End))
            .Append(DevilTalk(k_Transform, "T01_Ambush", ConversationRepeat.OneShot,
                new[] { "AMB-1", "AMB-2", "AMB-3", "AMB-4" }, Set(Devil, BaronRevealed), Set(Devil, IntroDone))).ToArray()));
    }

    // A tutorial still unfinished at nine starts the day again, with the finished steps done: the Devil scolds, names
    // the step the jester is at, and the Red Baron, out of sight, turns the day back once he has been heard.
    private static void TutorialRetries()
    {
        Condition[] stuck = If(InChapter(0), No(Knight, ToldOff), NotHeard(Princess, Girlfriend));
        Spec Scold(string line, params Condition[] where) =>
            Under(where, DevilTalk($"Scold_{line}", ConversationRepeat.Looping, new[] { "SC-1", line }));
        Rule(Devil, P3, End, stuck, Node<SequenceComposite>(
            PopIn("Scold", P3, End),
            Scold("ST0-1", FactIs(Devil, TutorialStep, 0)),
            Scold("ST1-1", FactIs(Devil, TutorialStep, 1)),
            Scold("ST2-1", FactIs(Devil, TutorialStep, 2)),
            Scold("ST3-1", FactIs(Devil, TutorialStep, 3), Has(Girlfriend)),
            Scold("ST4-1", FactIs(Devil, TutorialStep, 3), Lacks(Girlfriend))));
        NewDay("RB_Scold", P3, stuck);

        // Putting the new day where the last one got to. A secret heard without taking its song is heard again.
        Spec Resume(int step, int confession, params Condition[] more) => Under(
            more.Prepend(FactIs(Devil, TutorialStep, step)).ToArray(), Cue(Set(Knight, Confession, confession)));
        Rule(Devil, P1, End, If(InChapter(0), FactIs(Knight, Confession, 0), NotHeard(Princess, Girlfriend)),
            Node<SequenceComposite>(Resume(1, 1), Resume(2, 2), Resume(3, 3, Has(Girlfriend)), Resume(3, 2, Lacks(Girlfriend))));
    }

    // A speech over with the chapter unsolved: the court stays to react, then just before midnight a hint at the missing
    // step, and the day starts again.
    private static void DayEnds()
    {
        void Hint(string id, Condition[] when, params Condition[] more)
        {
            Rule(Devil, P5, End, when.Concat(more).Append(Closing()).ToArray(), Node<SequenceComposite>(
                PopIn(id, P5, End), DevilTalk(id, ConversationRepeat.Looping, new[] { id + "-1" })));
        }

        // chapter 1 also sends the jester back a little after the speech, like DS2
        void SoonHint(string id, Condition[] when, params Condition[] more)
        {
            Hint(id, when, more);
            Rule(Devil, P5, End, when.Concat(more).ToArray(), Node<SequenceComposite>(
                PopIn(id + "_Soon", P5, End, wait: FirstChapterReactions),
                DevilTalk(FirstChapterReactions, id + "_Soon", ConversationRepeat.Looping, new[] { id + "-1" }, Restart())));
        }

        Condition[] clergy = If(InChapter(1), Yes(Queen, SentHome), No(Devil, PriestSolved));
        SoonHint("E11", clergy, Lacks(Approved));
        SoonHint("E12", clergy, Has(Approved), Lacks(NoMoney));
        SoonHint("E13", clergy, Has(Approved), Has(NoMoney), Lacks(ChurchMoney));
        SoonHint("E14", clergy, Has(ChurchMoney));
        Condition[] royal = If(InChapter(2), Yes(Queen, SentHome), No(Queen, Confessed));
        Hint("E21", royal, No(Commander, Distracted));
        Hint("E22", royal, Yes(Commander, Distracted));
        Hint("E31", If(InChapter(3), Yes(Queen, SentHome), No(Queen, Confessed)));
        Hint("E32", If(InChapter(3), Yes(Knight, DeathAnnounced), Yes(Queen, Confessed)));
    }

    // The day starts again 2 seconds of play after these hold, which is after the Devil has had his say: time stands
    // still while he talks. The Red Baron does it because his entries start afresh every day.
    private static void NewDay(string id, int from, Condition[] when) =>
        Hidden(Baron, from, End, id, DevilSpot, when, AutoOnly(id, Pause(2f), new[] { Restart() }));

    // A chapter ends on a scene played out in the court. The Devil calls over a jester who is away as it starts, and
    // tells one who never came within reach of it what happened. saw: the witness's Fact, cleared every day.
    private static void Ending(string number, int from, int to, Condition[] playing, Condition onStage, Condition[] over,
        string place, float reach, Role witness, FactAsset saw)
    {
        Moment(from, to, $"CALL{number}", playing.Append(Away(place, reach)).ToArray(), new[] { $"CALL{number}-1" });
        Condition[] watched = playing.Append(Near(place, reach)).ToArray();
        if (onStage != null) watched = watched.Prepend(onStage).ToArray();
        Rule(Devil, from, to, watched, Cue(Set(witness, saw)));
        Moment(from, to, $"RC{number}", over.Append(No(witness, saw)).ToArray(), new[] { $"RC{number}-1" });
    }

    // What keeps the player moving: how to play, and where to go next. A tip is said once in the game; a reminder each
    // time its conditions start to hold again, e.g. once a day when its hours begin. The lines are the rows under
    // "Devil guidance" in the Writing Script; tips said inside a talk are rows under the line they follow there.
    private static void DevilGuidance()
    {
        // Holds from the start of each day until the Queen has had her first words, some seconds in.
        Condition dayStart = FactIs(King, AudienceStep, 0);
        // The chapters with a sober King to arrange: Royal Affair and Communist King.
        Condition[] later = If(NotChapter(0), NotChapter(1), NotChapter(4));
        Condition[] Later(params Condition[] more) => later.Concat(more).ToArray();

        // Tutorial
        Tip(P1, End, If(InChapter(0), FactIs(Knight, Confession, 2)), "DT01-1");
        // no wait: he pops in beside the jester and speaks at once. A wait let the jester walk to the gossip and start a talk,
        // which stopped the clock and left him standing beside the Duchess and Princess.
        Tip(0f, P1, End, If(InChapter(0), AtLeast(Knight, Confession, 3), Has(Girlfriend), NotHeard(Princess, Girlfriend)),
            "DT02-1", "DT02-2");
        Remind(P1, End, If(InChapter(0), AtLeast(Knight, Confession, 3), Lacks(Girlfriend)), "DT03-1");
        Remind(P2, P3, If(InChapter(0), Yes(Devil, IntroDone), FactIs(Knight, Confession, 0)), "DT04-1");

        // Rewinding and the song menu. The coherence tips count on the song menu starting with 3.
        Tip(P1, End, If(NotChapter(0), NotChapter(4), WhenPlayer(s_Missed, NumberCompare.AtLeast, 1f)), "DG01-1");
        Tip(P1, End, If(NotChapter(4), WhenPlayer(s_Coherence, NumberCompare.Below, 3f)), "DG02-1");
        Remind(P1, End, If(NotChapter(4), WhenPlayer(s_Coherence, NumberCompare.Below, 2f)), "DG03-1");

        // Chapter 1, Clergy Blues: what to do with each song as it's learned, and when to be where.
        //Tip(P1, End, If(InChapter(1), Has(Approved), Lacks(ChurchMoney)), "H101-1");
        Tip(P1, End, If(InChapter(1), Has(NoMoney), NotHeard(Duchess, NoMoney)), "H102-1");
        Tip(P1, End, If(InChapter(1), Has(ChurchMoney), NotHeard(Duchess, NoMoney)), "H103-1");
        Remind(P1, End, If(InChapter(1), Heard(Duchess, NoMoney), Lacks(ChurchMoney)), "H104-1");
        Remind(P1, P5, If(InChapter(1), Heard(Duchess, NoMoney), Has(ChurchMoney), No(Devil, PriestSolved)), "H105-1");
        Tip(P1, End, If(InChapter(1), Yes(Devil, PriestSolved)), "H106-1");
        Remind(P1, P2, If(InChapter(1), dayStart, Has(Approved), Lacks(ChurchMoney)), "H111-1");
        Remind(P1, P2, If(InChapter(1), dayStart, Has(ChurchMoney), No(Devil, PriestSolved)), "H112-1");
        Remind(P2, P3, If(InChapter(1), Lacks(NoMoney)), "H121-1");
        Remind(P4, P5, If(InChapter(1), Heard(Duchess, NoMoney), Has(ChurchMoney), No(Devil, PriestSolved)), "H141-1");
        Remind(P5, End, If(InChapter(1), No(Devil, PriestSolved)), "H151-1");

        // Chapters 2 and 3: Forgiveness+ at the boast, the lovers at nine, and in chapter 3 the door at ten.
        Remind(P1, P2, If(InChapter(2), dayStart), "H201-1");
        // "Confessing" is set as soon as the song lands, and the confession counts from then on, listened to or not.
        Remind(P1, P3, Later(Yes(Commander, Distracted), No(Queen, Confessing)), "H202-1");
        Remind(P3, P4, Later(Yes(Commander, Distracted), No(Queen, Confessing)), "H204-1");
        Remind(P3, P4, Later(No(Commander, Distracted), NotHeard(Commander, Forgiveness), No(Queen, Confessed)), "H205-1");
        Tip(P1, End, If(InChapter(3), Yes(Devil, PlotKnown)), "H301-1");
        Remind(P4, P5, If(InChapter(3), Yes(Queen, Confessing), NotHeard(Inquisitor, OnYourSide)), "H302-1");
        Remind(P4, P5, If(InChapter(3), No(Queen, Confessing), NotHeard(Inquisitor, OnYourSide)), "H303-1");
        Remind(P4, End, If(InChapter(3), Yes(Queen, Confessing), Heard(Inquisitor, OnYourSide)), "H304-1");
    }

    // The Devil standing at the spot: an entry to put beside a scene, under the conditions the two share. wait: the scene's
    // own, so he only shows as its first line does
    private static Spec PopIn(string id, int from, int to, string spot = DevilBeside, float wait = 0f)
    {
        s_Placed.Add(new Placed { From = from, To = to, Role = Devil, Id = "Dev_Pop_" + id, Destination = spot });
        Spec entry = ScheduleEntryNode("Dev_Pop_" + id, spot, true, null, null);
        return wait > 0f ? Delayed(wait, entry) : entry;
    }

    // A Devil scene, said once in the whole game: he appears for it when its conditions start to hold during these
    // hours, and is gone once it's been heard, when the Sets apply too.
    // A rewind doesn't take back a song or a lost heart, and a scene that waits on one isn't queued again after it, so
    // there he stands only while a Fact set along with the queueing says he is calling.
    private static void Moment(int from, int to, string id, Condition[] when, string[] ids, params Spec[] sets) =>
        Moment(0f, from, to, id, when, ids, sets);

    // wait: seconds of play after he arrives, e.g. once the talk that set it off is over
    private static void Moment(float wait, int from, int to, string id, Condition[] when, string[] ids, params Spec[] sets)
    {
        FactAsset said = Fact($"Story_Said_{id}", FactType.Bool);
        List<Spec> heard = sets.Prepend(Set(Devil, said)).ToList();
        var scene = new List<Spec>();
        Condition[] due = If(No(Devil, said));
        if (ReadsSomethingUnrewound(when))
        {
            FactAsset calling = Fact($"Story_Calling_{id}", FactType.Bool);
            scene.Add(Under(due, Cue(Set(Devil, calling))));
            heard.Add(Set(Devil, calling, 0f));
            due = If(Yes(Devil, calling));
        }
        scene.Add(Under(due, PopIn(id, from, to, wait: wait)));
        scene.Add(DevilTalk(wait, id, ConversationRepeat.OneShot, ids, heard.ToArray()));
        Rule(Devil, from, to, when, Node<SequenceComposite>(scene.ToArray()));
    }

    // Whether any of these asks about the player something a rewind may not take back: anything but a distance.
    private static bool ReadsSomethingUnrewound(Condition[] when)
    {
        bool Reads(Spec spec) => spec != null && (spec.Fields.Any(field => field.Value is PlayerCheck check && check != s_Distance && check != s_DayLeft)
                                                  || spec.Children.Any(Reads));
        return Reads(Under(when, null));
    }

    // A Devil line, once in the whole game, when a player check first reaches 1, e.g. the Fire effect on the jester.
    private static void Quip(string id, string check, string line, params Spec[] sets)
    {
        PlayerCheck measured = Check(check);
        if (measured == null) UnityEngine.Debug.LogError($"[Story] No player check \"{check}\" in {k_Checks}.");
        Rule(Devil, P1, End, null, Node<OnPlayerModifier>(Fields(("Check", measured), ("Compare", NumberCompare.AtLeast), ("Value", 1f)),
            Node<DevilConversationInteractionModifier>(Fields(("ConversationId", id), ("AutoStarts", true), ("Repeat", ConversationRepeat.OneShot)),
                sets.Prepend(SayLine(Devil, Get(line), false)).ToArray())));
    }

    // How long a tip or reminder waits once it's due (s_DelayDevilTips). What sets one off is often a song or a talk, and
    // he freezes everyone while he speaks, so this lets the listeners' replies be said first. Queued, it still plays.
    private static float GuidanceWait => s_DelayDevilTips ? s_TipsDelaySeconds : 0f;

    // A tip, the first time it's useful.
    private static void Tip(int from, int to, Condition[] when, params string[] ids) =>
        Tip(GuidanceWait, from, to, when, ids);

    private static void Tip(float wait, int from, int to, Condition[] when, params string[] ids) =>
        Moment(wait, from, to, ids[0].Split('-')[0], when, ids);

    // Said again each time its conditions start to hold, as a bubble with no Devil.
    private static void Remind(int from, int to, Condition[] when, params string[] ids) =>
        Rule(Devil, from, to, when, DevilTalk(GuidanceWait, ids[0].Split('-')[0], ConversationRepeat.Looping, ids));

    private static void Speak(int from, int to, string id, ConversationRepeat repeat, Condition[] when, string[] ids,
        params Spec[] sets) => Rule(Devil, from, to, when, DevilTalk(id, repeat, ids, sets));

    // A Devil conversation that starts by itself when the conditions around it start to hold.
    private static Spec DevilTalk(string id, ConversationRepeat repeat, string[] ids, params Spec[] sets) =>
        DevilTalk(0f, id, repeat, ids, sets);

    // One that starts these seconds of play later: time stands still for everyone else while he talks, so what has to
    // happen first, like the Red Baron going up in smoke, needs them.
    private static Spec DevilTalk(float wait, string id, ConversationRepeat repeat, string[] ids, params Spec[] sets)
    {
        Line[] picked = Chained(Pick(WithAppended(id, ids)));
        IEnumerable<Spec> lines = picked.Select((line, i) => SayLine(Devil, line, WithPrevious(picked, i)));
        Spec talk = Node<DevilConversationInteractionModifier>(
            Fields(("ConversationId", id), ("AutoStarts", true), ("Repeat", repeat)), lines.Concat(sets).ToArray());
        return Cue(wait > 0f ? Delayed(wait, talk) : talk);
    }

    // Once the player is these meters from the NPC.
    private static Spec OnAway(float meters, Spec set) =>
        Node<OnPlayerModifier>(Fields(("Check", s_Distance), ("Compare", NumberCompare.AtLeast), ("Value", meters)), set);

    // A reset cycle: the day starts again, keeping the songs, the journal and the Devil's progress.
    // with a chapter, its title shows at the top as the new day fades in, the first time only
    private static Spec Restart(string chapter = "", string chapterName = "") =>
        Node<ResetCycleAction>(Fields(("KeepsDevilProgress", true), ("KeepsJournalProgress", true), ("Chapter", chapter), ("ChapterName", chapterName)));
}
