using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Unity.Behavior;
using UnityEditor;
using UnityEngine;
using static RuleGraphBuilder;

// The story with Assets/Data/Story/StoryLinesExtended.json on top: lines and Devil sequences added without touching the
// builder. Tools > Rules > Rebuild Story Graph (Extended); the plain Rebuild Story Graph leaves them out again. Part of
// StoryGraphBuilder, so a sequence is built by the same Moment and Speak as the story's own.
//
// lines: script lines like StoryLines.json's (id, speaker, text, bubble, seconds, skipWith...), each placed by
//   after         the line it follows, wherever that line is said: a talk, a Devil scene, a song reply or a hush
//   conversation  the conversation it ends, by its id, e.g. "CB06" or "H103". A talk with songs is sung to on its last
//                 line, so a line appended there takes the song bubble: use after to stay before it
//   neither       said only where a sequence names it
// sequences: Devil scenes and reminders
//   kind    "moment": once in the whole game, he pops in beside the jester. "scene": he pops in each time it starts to
//           hold and stays while it does, so its sets should end it, e.g. clear the Fact it waits on. "remind": a bare
//           bubble each time it starts to hold
//   id      its conversation id. from, to: its hours, 19 to 24 (the whole day if left out). wait: seconds before a moment
//   lines   line ids, from either file
//   when    conditions that all hold: { "kind", "who", "name", "compare", "value" }, kind being
//           chapter / notChapter (value), fact (who, name, compare, value), heard / notHeard (who, name: a song title),
//           has / lacks (name: a song title), player (name: a check in Assets/Data/PlayerChecks, compare, value).
//           compare is Is, AtLeast or Below, Is if left out
//   sets    Facts set once it's been heard: { "who", "fact", "value" }, a new fact made as a Bool. restart: the day starts
//           again after it
// The song menu sets the Devil's Story_AllCoherenceLost to 1 as coherence runs out (its All Coherence Loss Fact), and his
// Facts last through the reset: a scene waiting on it is said as the new day starts.
internal static partial class StoryGraphBuilder
{
    private const string k_Extension = "Assets/Data/Story/StoryLinesExtended.json";

    [Serializable] private class Extension { public List<AddedLine> lines = new(); public List<Sequence> sequences = new(); }
    [Serializable] private class AddedLine : Line { public string after, conversation; }
    [Serializable] private class When { public string kind, who, name, compare; public float value; }
    [Serializable] private class SetFact { public string who, fact; public float value; }

    [Serializable]
    private class Sequence
    {
        public string id, kind;
        public int from, to;
        public float wait;
        public bool restart;
        public string[] lines = Array.Empty<string>();
        public List<When> when = new();
        public List<SetFact> sets = new();
    }

    private static Extension s_Extension;

    [MenuItem("Tools/Rules/Rebuild Story Graph (Extended)")]
    private static void RebuildExtended() => Build(extended: true);

    private static bool LoadExtension()
    {
        if (!File.Exists(k_Extension))
        {
            Debug.LogError($"[Story] No extension at {k_Extension}.");
            return false;
        }
        s_Extension = JsonUtility.FromJson<Extension>(File.ReadAllText(k_Extension));
        foreach (AddedLine line in s_Extension.lines)
        {
            if (s_Lines.ContainsKey(line.id))
            {
                Debug.LogError($"[Story] {k_Extension}: \"{line.id}\" is already a line.");
                return false;
            }
            line.text = WithKeys(line.text);
            s_Lines[line.id] = line;
            s_Order.Add(line.id);
        }
        foreach (AddedLine line in s_Extension.lines)
        {
            if (!string.IsNullOrEmpty(line.after))
            {
                if (!s_Lines.ContainsKey(line.after) || After(line.after, line.id))
                {
                    Debug.LogError($"[Story] {k_Extension}: \"{line.id}\" is after \"{line.after}\", which isn't a line or comes after it.");
                    return false;
                }
                Add(s_After, line.after, line.id);
            }
            else if (!string.IsNullOrEmpty(line.conversation)) Add(s_Appended, line.conversation, line.id);
        }
        return true;
    }

    // whether id is of, or placed after it through extension lines; a loop among them counts too
    private static bool After(string id, string of)
    {
        string at = id;
        for (int steps = 0; !string.IsNullOrEmpty(at); steps++, at = (s_Lines.GetValueOrDefault(at) as AddedLine)?.after)
            if (at == of || steps > s_Extension.lines.Count) return true;
        return false;
    }

    private static void Add(Dictionary<string, List<string>> to, string key, string id)
    {
        if (!to.TryGetValue(key, out List<string> ids)) to[key] = ids = new List<string>();
        ids.Add(id);
    }

    // After the story's own rules, so a tie between equally specific ones goes to the story.
    private static void ExtendedStory()
    {
        foreach (Sequence sequence in s_Extension.sequences)
        {
            if (!TryWhen(sequence, out Condition[] when) || !TrySets(sequence, out Spec[] sets)) continue;
            int from = sequence.from > 0 ? sequence.from : P1, to = sequence.to > 0 ? sequence.to : End;
            if (sequence.kind == "moment") Moment(sequence.wait, from, to, sequence.id, when, sequence.lines, sets);
            else if (sequence.kind == "scene")
                Rule(Devil, from, to, when, Node<SequenceComposite>(PopIn(sequence.id, from, to, wait: sequence.wait),
                    DevilTalk(sequence.wait, sequence.id, ConversationRepeat.Looping, sequence.lines, sets)));
            else if (sequence.kind == "remind") Speak(from, to, sequence.id, ConversationRepeat.Looping, when, sequence.lines, sets);
            else Debug.LogError($"[Story] {k_Extension}: sequence {sequence.id} is a \"{sequence.kind}\", not a moment, a scene or a remind.");
        }
        RuleTrees();
    }

    private static bool TryWhen(Sequence sequence, out Condition[] when)
    {
        when = sequence.when.Select(ConditionOf).ToArray();
        int unread = Array.IndexOf(when, null);
        if (unread < 0) return true;
        When w = sequence.when[unread];
        Debug.LogError($"[Story] {k_Extension}: sequence {sequence.id} has a condition it can't read: " +
                       $"kind \"{w.kind}\", who \"{w.who}\", name \"{w.name}\", compare \"{w.compare}\".");
        return false;
    }

    private static bool TrySets(Sequence sequence, out Spec[] sets)
    {
        sets = sequence.sets.Select(set => TryWho(set.who, out Role who) && !string.IsNullOrEmpty(set.fact)
            ? Set(who, Fact(set.fact, FactType.Bool), set.value) : null).ToArray();
        if (Array.IndexOf(sets, null) >= 0)
        {
            Debug.LogError($"[Story] {k_Extension}: sequence {sequence.id} sets a Fact without a who or a fact it can read.");
            return false;
        }
        if (sequence.restart) sets = sets.Append(Restart()).ToArray();
        return true;
    }

    // null when its kind, who, name or compare isn't one there is
    private static Condition ConditionOf(When w)
    {
        bool compares = Enum.TryParse(string.IsNullOrEmpty(w.compare) ? "Is" : w.compare, out NumberCompare compare);
        bool known = TryWho(w.who, out Role who);
        bool chapter = w.value >= 0 && w.value < Chapter.Length;
        Song song = s_Songs.GetValueOrDefault(w.name ?? "");
        PlayerCheck check = w.kind == "player" && !string.IsNullOrEmpty(w.name) ? Check(w.name) : null;
        return w.kind switch
        {
            "chapter" when chapter => InChapter((int)w.value),
            "notChapter" when chapter => NotChapter((int)w.value),
            "fact" when known && compares && !string.IsNullOrEmpty(w.name) => FactIs(who, Fact(w.name, FactType.Bool), w.value, compare),
            "heard" when known && song != null => Heard(who, song),
            "notHeard" when known && song != null => NotHeard(who, song),
            "has" when song != null => Has(song),
            "lacks" when song != null => Lacks(song),
            "player" when check != null && compares => WhenPlayer(check, compare, w.value),
            _ => null,
        };
    }

    // a Role by name, the Red Baron by his
    private static bool TryWho(string name, out Role who)
    {
        who = name == "Red Baron" ? Baron : default;
        return name == "Red Baron" || Enum.TryParse(name, out who);
    }
}
