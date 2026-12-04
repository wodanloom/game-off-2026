using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Unity.Behavior;
using UnityEditor;
using UnityEngine;
using static RuleGraphBuilder;

// rule trees: Assets/Data/Story/RuleTrees/*.json, built with the extended story into the builder's own calls, so schedule
// entries, talks and their lines are added in json only. Ch1_Princess.json is an example.
internal static partial class StoryGraphBuilder
{
    private const string k_RuleTrees = "Assets/Data/Story/RuleTrees";
    private const string k_NavigationTargets = "Assets/Data/NavigationTargets";

    // a condition and its opposite, null when one condition can't say it
    private readonly struct TreeCondition
    {
        public readonly Condition Yes, No;
        public TreeCondition(Condition yes, Condition no) { Yes = yes; No = no; }
    }

    private static string s_Tree; // the file being read, for its errors
    // each tree entry with the story entries it says it overrides and the schedule entries it made
    private static readonly List<TreeMade> s_TreeMade = new();

    private sealed class TreeMade
    {
        public string File, Id;
        public Role Who;
        public int From, To;
        public int[] Chapters;              // its onChapters, null for every chapter
        public List<TreeCondition> Facts;   // its other conditions
        public string[] Overrides;          // story entries it cuts out of its way
        public string[] Yields;             // story entries that keep winning over it: it's cut out of theirs
        public bool Conflicts;              // "overrides": "conflicts": every story entry it clashes with
        public string Copies;               // "copies": the story entry it's meant to be, checked as it's built
        public bool Edited;                 // "edited": true, changed from it on purpose: differences are logged, not warned of
        public List<Placed> Made;
    }

    // after the extension's sequences, so a tie between equally specific rules goes to the story
    private static void RuleTrees()
    {
        s_TreeMade.Clear();
        if (!Directory.Exists(k_RuleTrees)) return;
        foreach (string path in Directory.GetFiles(k_RuleTrees, "*.json").OrderBy(path => path))
        {
            s_Tree = Path.GetFileName(path);
            JObject tree;
            try { tree = JObject.Parse(File.ReadAllText(path)); }
            catch (JsonException e) { TreeError($"isn't json it can read: {e.Message}"); continue; }
            if (!TryChapters(tree["onChapters"], out List<TreeCondition> chapters, out int[] on)
                || !TryConditions(tree["when"], out List<TreeCondition> shared)) continue;
            foreach (JToken rule in tree["rules"] as JArray ?? new JArray())
                if (rule is JObject read && (read["moment"] ?? read["remind"] ?? read["hint"]) != null) TreeMoment(read, chapters, on, shared);
                else if (rule is JObject cue && cue["cue"] != null) TreeCue(cue, chapters, on, shared);
                else if (rule is JObject removal && removal["removes"] != null) TreeRemove(removal, on);
                else if (rule is JObject read2) TreeRule(read2, chapters, on, shared);
                else TreeError($"a rule isn't an object: {rule.ToString(Formatting.None)}");
        }
        YieldAsCopied();
        ApplyOverrides();
        CheckCopies();
    }

    // a rule's own onChapters take the place of the tree's
    private static void TreeRule(JObject rule, List<TreeCondition> chapters, int[] on, List<TreeCondition> shared)
    {
        if (!TryWho((string)rule["who"], out Role who)) { TreeError($"a rule's who isn't a role: \"{rule["who"]}\""); return; }
        if (!TryRuleHours(rule, out int from, out int to))
        {
            TreeError($"{who}'s hours aren't a from and a to within the day ({FirstHour} to {LastHour}), e.g. \"hours\": {{ \"from\": 19, \"to\": 21 }}");
            return;
        }
        if (rule["onChapters"] != null && !TryChapters(rule["onChapters"], out chapters, out on)) return;
        // several chapters: the rule once for each, as "chapter N", so in each it wins and loses as a rule for that chapter alone
        if (on != null && on.Length > 1)
        {
            foreach (int chapter in on)
                TreeRuleIn(rule, who, from, to, new List<TreeCondition> { new TreeCondition(InChapter(chapter), NotChapter(chapter)) }, new[] { chapter }, shared);
            return;
        }
        TreeRuleIn(rule, who, from, to, chapters, on, shared);
    }

    private static void TreeRuleIn(JObject rule, Role who, int from, int to, List<TreeCondition> chapters, int[] on, List<TreeCondition> shared)
    {
        if (!TryConditions(rule["when"], out List<TreeCondition> when)) return;
        when = shared.Concat(when).ToList();
        if (!(rule["branches"] is JArray branches))
        {
            TreeEntry(rule, who, from, to, chapters, on, when);
            return;
        }
        // tried top to bottom: below a branch, the opposite of its one condition
        var above = new List<TreeCondition>();
        List<JObject> listed = branches.OfType<JObject>().ToList();
        foreach (JObject branch in listed)
        {
            if (!TryConditions(branch["if"], out List<TreeCondition> own)) continue;
            // a branch may have its own hours
            int start = from, end = to;
            if (branch["hours"] != null && !TryRuleHours(branch, out start, out end))
            {
                TreeError($"branch {branch["entry"]}'s hours aren't a from and a to within the day ({FirstHour} to {LastHour})");
                continue;
            }
            IEnumerable<TreeCondition> passed = above.Where(c => c.No != null).Select(c => new TreeCondition(c.No, c.Yes));
            TreeEntry(branch, who, start, end, chapters, on, when.Concat(passed).Concat(own).ToList());
            if (own.Count == 1) above.Add(own[0]);
            else if (own.Count > 1 && branch != listed[listed.Count - 1])
                TreeWarning($"branch {branch["entry"]} has several conditions, so the branches below win over it only with fewer");
        }
    }

    // "removes": story entries taken out in its onChapters, e.g. a chapter's own scenes so it plays as another; only ones that
    // hold in no other chapter, so taking them out changes nothing elsewhere
    private static void TreeRemove(JObject removal, int[] on)
    {
        if (removal["onChapters"] != null && !TryChapters(removal["onChapters"], out _, out on)) return;
        if (on == null) { TreeError("a removes has no onChapters, and only takes entries out of chapters"); return; }
        foreach (string listed in (removal["removes"] as JArray)?.Select(r => (string)r) ?? Enumerable.Empty<string>())
        {
            List<Placed> found = s_Placed.Where(p => p.Id == listed && p.Spec != null && !s_TreeMade.Any(tree => tree.Made.Contains(p))).ToList();
            if (found.Count == 0) { TreeError($"removes \"{listed}\", which isn't a story entry"); continue; }
            bool elsewhere = found.Any(p =>
            {
                List<int> held = Checks(p.Spec).checks.Where(c => c.Kind == "story" && !c.Negate).Select(c => Array.IndexOf(Chapter, c.What)).ToList();
                return held.Count == 0 || held.Any(chapter => !on.Contains(chapter));
            });
            if (elsewhere) { TreeError($"removes {listed}, which holds in chapters it isn't on: copy it for them instead"); continue; }
            s_Placed.RemoveAll(found.Contains);
            Debug.Log($"[Story] {k_RuleTrees}/{s_Tree}: removes {listed} in chapter(s) {string.Join(", ", on)}");
        }
    }

    // a cue, as the builder's Rule with a Cue: its "sets" the moment its conditions start to hold within its hours, whatever
    // its character is doing, e.g. counting on the Devil, who keeps his facts from day to day
    private static void TreeCue(JObject cue, List<TreeCondition> chapters, int[] on, List<TreeCondition> shared)
    {
        string id = (string)cue["cue"];
        if (!TryWho((string)cue["who"], out Role who)) { TreeError($"cue {id}'s who isn't a role: \"{cue["who"]}\""); return; }
        if (!TryRuleHours(cue, out int from, out int to))
        {
            TreeError($"cue {id}'s hours aren't a from and a to within the day ({FirstHour} to {LastHour})");
            return;
        }
        if (cue["onChapters"] != null && !TryChapters(cue["onChapters"], out chapters, out _)) return;
        if (!TryConditions(cue["when"], out List<TreeCondition> when) || !TryTreeSets(cue["sets"], out Spec[] sets) || sets.Length == 0)
        {
            TreeError($"cue {id} is left out: its when or sets can't be read, or it sets nothing");
            return;
        }
        Condition[] conditions = chapters.Concat(shared).Concat(when).Select(c => c.Yes).ToArray();
        // each set re-checks the conditions as it applies, so one that changes a fact they check ends the sets after it
        List<TreeCheck> checks = Checks(Under(conditions, Node<ScheduleEntryModifier>())).checks;
        if (sets.Take(sets.Length - 1).Any(set => FieldOf(set, "Fact") is object fact
                && checks.Any(check => check.Kind == "fact" && Equals(check.What, fact) && Equals(check.Who, FieldOf(set, "Who")))))
        {
            TreeError($"cue {id} is left out: a set changes a fact it checks before its other sets, so they'd be skipped; put that set last, or split the cue");
            return;
        }
        Rule(who, from, to, conditions, Cue(sets));
    }

    // a Devil moment, as the builder's Moment: its "lines" said once in the game when the conditions start to hold, "wait"
    // seconds after, then its "sets". "remind" for one said again each time they start to hold, a bubble with no Devil, as
    // its Remind; "hint" for one at the day's close each day, the Devil there, as its Hint. "overrides": builder ones by
    // id, taken out where they only hold in its chapters
    private static void TreeMoment(JObject moment, List<TreeCondition> chapters, int[] on, List<TreeCondition> shared)
    {
        string kind = moment["moment"] != null ? "moment" : moment["remind"] != null ? "remind" : "hint";
        string id = (string)moment[kind];
        if (!TryRuleHours(moment, out int from, out int to))
        {
            TreeError($"{kind} {id}'s hours aren't a from and a to within the day ({FirstHour} to {LastHour})");
            return;
        }
        if (moment["onChapters"] != null && !TryChapters(moment["onChapters"], out chapters, out on)) return;
        if (!TryConditions(moment["when"], out List<TreeCondition> when) || !TryTreeLines(moment["lines"], id + "-t", Devil, out string[] ids)
            || !TryTreeSets(moment["sets"], out Spec[] sets) || ids.Length == 0)
        {
            TreeError($"{kind} {id} is left out: its when, lines or sets can't be read, or it has no lines");
            return;
        }
        string copies = (string)moment["copies"];
        (int From, int To, Role Role, Spec Spec) original = copies == null ? default : s_Rules.FirstOrDefault(rule => Says(rule.Spec, copies));
        IEnumerable<string> overridden = (moment["overrides"] as JArray)?.Select(o => (string)o) ?? Enumerable.Empty<string>();
        foreach (string listed in copies == null ? overridden : overridden.Append(copies).Distinct())
        {
            if (s_Rules.RemoveAll(rule => Says(rule.Spec, listed) && Within(rule.Spec)) == 0)
            {
                TreeError($"{kind} {id} overrides \"{listed}\", which isn't a Devil moment that only holds in its chapters");
                continue;
            }
            s_Placed.RemoveAll(p => p.Id == "Dev_Pop_" + listed && p.Spec == null);
            Debug.Log($"[Story] {k_RuleTrees}/{s_Tree}: {kind} {id} overrides the Devil's {listed}");
        }
        Condition[] conditions = chapters.Concat(shared).Concat(when).Select(c => c.Yes).ToArray();
        if (kind == "moment") Moment((float?)moment["wait"] ?? 0f, from, to, id, conditions, ids, sets);
        else if (kind == "remind") Rule(Devil, from, to, conditions, DevilTalk(GuidanceWait, id, ConversationRepeat.Looping, ids, sets));
        else Rule(Devil, from, to, conditions.Append(Closing()).ToArray(),
            Node<SequenceComposite>(PopIn(id, from, to), DevilTalk(id, ConversationRepeat.Looping, ids, sets)));
        // "copies": the builder moment it's meant to be, the same hours, conditions and nodes
        if (copies != null)
        {
            var made = s_Rules[s_Rules.Count - 1];
            if (original.Spec != null && made.From == original.From && made.To == original.To && SameSpec(made.Spec, original.Spec, false))
                Debug.Log($"[Story] {k_RuleTrees}/{s_Tree}: {kind} {id} copies {copies} exactly");
            else if (original.Spec != null && ((bool?)moment["edited"] ?? false)) Debug.Log($"[Story] {k_RuleTrees}/{s_Tree}: {kind} {id} copies {copies}, edited");
            else TreeWarning($"{kind} {id} isn't an exact copy of {copies}" + (original.Spec == null ? ": there's no such builder one" : ""));
        }

        bool Says(Spec spec, string talk) => spec != null && (Equals(FieldOf(spec, "ConversationId"), talk) || spec.Children.Any(child => Says(child, talk)));
        // the chapters a builder rule checks it's in, from its conditions down
        bool Within(Spec spec)
        {
            var checks = new List<int>();
            for (; spec != null && (spec.Type == typeof(WhenModifier) || spec.Type == typeof(WhenPlayerModifier)); spec = spec.Children.FirstOrDefault())
                if (FieldOf(spec, "StorylineIs") is object storyline && FieldOf(spec, "Negate") is not true) checks.Add(Array.IndexOf(Chapter, storyline));
            return on == null || checks.Count > 0 && checks.All(on.Contains);
        }
    }

    private static void TreeEntry(JObject entry, Role who, int from, int to, List<TreeCondition> chapters, int[] on, List<TreeCondition> facts)
    {
        List<TreeCondition> when = chapters.Concat(facts).ToList();
        string id = (string)entry["entry"];
        if (string.IsNullOrEmpty(id)) { TreeError($"one of {who}'s entries has no \"entry\" id"); return; }
        int placed = s_Placed.Count;
        if (!TryAutolines(entry["before"], who, id, out var before) || !TryRoute(entry, who, id, out var stops)) return;
        Condition[] conditions = when.Select(c => c.Yes).ToArray();
        // "starts": the state its day starts in, set as the graph starts whatever its hours, by field name like a set's
        Spec starts = null;
        if (entry["starts"] is JObject start)
        {
            if (!TryStateFields(start, typeof(SetInitialStateAction), $"{id}'s starts", out var fields)) return;
            starts = Node<SetInitialStateAction>(fields.ToArray());
        }
        // "sets": set the moment it begins, before its walk and talk; on the first entry it makes
        if (!TryTreeSets(entry["sets"], out Spec[] begin)) return;
        Spec first = begin.Length > 0 ? Cue(begin) : null;
        TreeTalkParts talk = null;
        if (entry["talk"] is JObject spoken && (talk = ReadTreeTalk(spoken, id, who)) == null) return;
        // "body": nodes after the rest, on its last entry; "wait": seconds it stays put once picked before it begins, as the
        // builder's AddEntry wait
        if (!TryBody(entry["body"], who, from, to, stops[stops.Count - 1].Spot, id, out List<Spec> nodes)) return;
        float wait = (float?)entry["wait"] ?? 0f;
        // "hideAt": where it goes out of sight once there, "visible": false hides it, as the builder's ToKingsRoom and Hidden
        string hideAt = entry["hideAt"] == null ? null : TreeSpot((string)entry["hideAt"]);
        bool visible = (bool?)entry["visible"] ?? true;

        float delay = (float?)entry["delay"] ?? 0f;
        if (delay > 0f || before.Lines.Count > 0)
        {
            // stays where it stands through its before lines and the delay, then the entry below takes over
            FactAsset go = Fact($"Story_{id}_Go", FactType.Bool);
            (string own, Spec[] others) = Staying(who, before, delay, spec => spec, id);
            Entry(who, from, to, id + "_Delay", null, conditions.Append(No(who, go)).ToArray(),
                others.Prepend(starts).Prepend(first).Append(AutoOnly(id + "_Delay", own, new[] { Set(who, go) })).ToArray());
            conditions = conditions.Append(Yes(who, go)).ToArray();
            first = null;
        }

        // each stop but the last: walks there, says its arrived lines once there, then the next one takes over
        for (int i = 0; i < stops.Count - 1; i++)
        {
            string via = $"{id}_Via{i + 1}";
            FactAsset passed = Fact($"Story_{via}", FactType.Bool);
            (string own, Spec[] others) = Staying(who, stops[i].Arrived, 0f, spec => Ready(who)(spec), via);
            Entry(who, from, to, via, stops[i].Spot, conditions.Append(No(who, passed)).ToArray(),
                Walking(who, stops[i].Walking).Concat(others).Prepend(starts).Prepend(first).Append(AutoOnly(via, own, new[] { Set(who, passed) })).ToArray());
            conditions = conditions.Append(Yes(who, passed)).ToArray();
            first = null;
        }

        var end = stops[stops.Count - 1];
        Spec[] staying = Walking(who, end.Walking).Concat(Arrived(who, end.Arrived)).Prepend(starts).ToArray();
        Spec[] body = staying.Prepend(first).ToArray();
        // as TalkEntry, the sets go on the talk's entry, not the one it waits on
        if (talk != null) TreeTalk(talk, id, who, from, to, end.Spot, conditions, body.Concat(nodes).ToArray(), staying, wait);
        else AddEntry(who, from, to, id, end.Spot, conditions, visible, null, body.Concat(nodes).ToArray(), hideAt, wait);

        // "overrides": story entries cut out of its way (see Cut), or "conflicts" for all it clashes with. "priority", the last
        // resort: the Priority of each entry it made, winning over every entry with a lower one that also applies
        List<Placed> made = s_Placed.Skip(placed).ToList();
        OverrideSaid(id, on, entry["overridesSaid"]);
        if ((int?)entry["priority"] is int priority && priority != 0)
            foreach (Spec node in made.Select(p => EntryNode(p.Spec)).Where(node => node != null))
                node.Fields = node.Fields.Append(("Priority", (object)priority)).ToArray();
        s_TreeMade.Add(new TreeMade
        {
            File = s_Tree, Id = id, Who = who, From = from, To = to, Chapters = on, Facts = facts, Made = made,
            Conflicts = (string)(entry["overrides"] as JValue) == "conflicts",
            Overrides = (entry["overrides"] as JArray)?.Select(listed => (string)listed).ToArray() ?? Array.Empty<string>(),
            Yields = (entry["yields"] as JArray)?.Select(listed => (string)listed).ToArray() ?? Array.Empty<string>(),
            Copies = (string)entry["copies"], Edited = (bool?)entry["edited"] ?? false,
        });
    }

    // ---------------------------------------------------------------- overrides

    // one value an entry checks, read back from its condition nodes
    private readonly struct TreeCheck
    {
        public readonly string Kind; // fact, story, heard or other
        public readonly object Who, What;
        public readonly NumberCompare Compare;
        public readonly float Value;
        public readonly bool Negate;

        public TreeCheck(string kind, object who = null, object what = null, NumberCompare compare = NumberCompare.Is, float value = 0f, bool negate = false)
        {
            Kind = kind; Who = who; What = what; Compare = compare; Value = value; Negate = negate;
        }
    }

    // each tree entry against the story's entries for its character at its hours that can apply along with it: the ones
    // it overrides are cut where they'd still win; a listed override that isn't one is an error; ones it takes over unlisted, and ones that still
    // win over it, are warnings
    private static void ApplyOverrides()
    {
        foreach (TreeMade tree in s_TreeMade.Where(tree => tree.Yields.Length > 0 && tree.Made.Count > 0)) Yield(tree);
        var fromTrees = new HashSet<Placed>(s_TreeMade.SelectMany(tree => tree.Made));
        // a copy wins and loses as its story entry did (YieldAsCopied), so it needs no overrides
        foreach (TreeMade tree in s_TreeMade.Where(tree => tree.Made.Count > 0 && tree.Copies == null))
        {
            s_Tree = tree.File;
            Placed first = tree.Made[0]; // the least specific it made: what beats it beats them all
            List<Placed> story = s_Placed.Where(p => !fromTrees.Contains(p) && p.Role == tree.Who && p.From < tree.To && p.To > tree.From).ToList();
            foreach (string listed in tree.Overrides.Where(listed => story.All(p => p.Id != listed)))
                TreeError($"{tree.Id} overrides \"{listed}\", which isn't one of {tree.Who}'s story entries at its hours");
            (int priority, List<TreeCheck> own) = Checks(first.Spec);
            var cut = new List<string>();
            var taken = new List<string>();
            var losing = new List<string>();
            foreach (Placed p in story)
            {
                (int theirPriority, List<TreeCheck> theirs) = Checks(p.Spec);
                if (own.Any(a => theirs.Any(b => Contradict(a, b)))) continue;
                // one it already wins over stays whole: a cut piece checks more, so it could start beating others
                if (tree.Conflicts || tree.Overrides.Contains(p.Id))
                {
                    if (Outranks(priority, own, theirPriority, theirs) || Cut(p, tree, theirs)) cut.Add(p.Id);
                }
                else if (Outranks(priority, own, theirPriority, theirs)) taken.Add(p.Id);
                else losing.Add(p.Id);
            }
            if (cut.Count > 0) Debug.Log($"[Story] {k_RuleTrees}/{s_Tree}: {tree.Id} overrides {tree.Who}'s {string.Join(", ", cut.Distinct())}");
            if (taken.Count > 0) TreeWarning($"{tree.Id} takes over {tree.Who}'s {string.Join(", ", taken.Distinct())} when it applies: list them in overrides if that's meant");
            if (losing.Count > 0) TreeWarning($"{tree.Id} loses to {tree.Who}'s {string.Join(", ", losing.Distinct())} when both apply: list them in overrides to win");
        }
    }

    // a copy yields to the story entries that beat what it copies, so the chapter it adds doesn't make it win more
    private static void YieldAsCopied()
    {
        var fromTrees = new HashSet<Placed>(s_TreeMade.SelectMany(tree => tree.Made));
        var copied = new HashSet<string>(s_TreeMade.Where(tree => tree.Copies != null).Select(tree => tree.Copies));
        foreach (TreeMade tree in s_TreeMade.Where(tree => tree.Copies != null && tree.Made.Count > 0))
        {
            Placed original = s_Placed.FirstOrDefault(p => !fromTrees.Contains(p) && p.Role == tree.Who && p.Id == tree.Copies);
            if (original == null) continue;
            (int priority, List<TreeCheck> theirs) = Checks(original.Spec);
            List<TreeCheck> own = Checks(tree.Made[0].Spec).checks;
            int at = s_Placed.IndexOf(original);
            int from = Math.Max(tree.From, original.From), to = Math.Min(tree.To, original.To);
            string[] beaten = s_Placed.Where(p => !fromTrees.Contains(p) && p.Role == tree.Who && p != original && p.From < to && p.To > from
                    && !copied.Contains(p.Id.EndsWith("_Wait") ? p.Id.Substring(0, p.Id.Length - 5) : p.Id))
                .Where(p =>
                {
                    (int other, List<TreeCheck> checks) = Checks(p.Spec);
                    return !own.Any(a => checks.Any(b => Contradict(a, b)))
                           && (Outranks(other, checks, priority, theirs) || !Outranks(priority, theirs, other, checks) && s_Placed.IndexOf(p) < at);
                })
                .Select(p => p.Id).ToArray();
            tree.Yields = tree.Yields.Concat(beaten).Distinct().ToArray();
        }
    }

    // each copy against its story entry and that entry's twins (_Wait): the same nodes, hours and waits, and the same
    // conditions but its chapters
    private static void CheckCopies()
    {
        var fromTrees = new HashSet<Placed>(s_TreeMade.SelectMany(tree => tree.Made));
        foreach (TreeMade tree in s_TreeMade.Where(tree => tree.Copies != null))
        {
            s_Tree = tree.File;
            var differences = new List<string>();
            foreach (Placed made in tree.Made.GroupBy(p => p.Id).Select(group => group.First()))
            {
                string id = tree.Copies + made.Id.Substring(tree.Id.Length);
                Placed original = s_Placed.FirstOrDefault(p => !fromTrees.Contains(p) && p.Role == tree.Who && p.Id == id);
                if (original == null) differences.Add($"there's no story entry {id}");
                else if (made.From != original.From || made.To != original.To) differences.Add($"{made.Id}'s hours aren't {id}'s");
                else if (!Waits(made.Spec).SequenceEqual(Waits(original.Spec)) || !SameSpec(EntryNode(made.Spec), EntryNode(original.Spec), true))
                    differences.Add($"{made.Id}'s nodes aren't {id}'s");
            }
            Placed first = s_Placed.FirstOrDefault(p => !fromTrees.Contains(p) && p.Role == tree.Who && p.Id == tree.Copies);
            if (first != null)
            {
                List<TreeCheck> theirs = Checks(first.Spec).checks;
                List<TreeCheck> said = Checks(Under(tree.Facts.Select(c => c.Yes).ToList(), Node<ScheduleEntryModifier>())).checks;
                foreach (TreeCheck check in said.ToList())
                    if (theirs.Remove(check)) said.Remove(check);
                if (theirs.Count > 0 || said.Count > 0) differences.Add($"its when has {said.Count} check(s) {tree.Copies} doesn't, and lacks {theirs.Count} it has");
            }
            if (differences.Count == 0) Debug.Log($"[Story] {k_RuleTrees}/{s_Tree}: {tree.Id} copies {tree.Copies} exactly");
            else if (tree.Edited) Debug.Log($"[Story] {k_RuleTrees}/{s_Tree}: {tree.Id} copies {tree.Copies}, edited: {string.Join("; ", differences)}");
            else TreeWarning($"{tree.Id} isn't an exact copy of {tree.Copies}: {string.Join("; ", differences)}");
        }

        IEnumerable<float> Waits(Spec spec)
        {
            for (; spec != null && spec.Type != typeof(ScheduleEntryModifier); spec = spec.Children.FirstOrDefault())
                if (spec.Type == typeof(WaitModifier)) yield return FieldOf(spec, "Seconds") is float seconds ? seconds : 0f;
        }
    }

    // nodes, fields in any order (an entry's own Id aside) and children in order
    private static bool SameSpec(Spec a, Spec b, bool entry)
    {
        if (a == null || b == null) return a == b;
        var x = a.Fields.Where(f => !(entry && f.Name == "Id")).OrderBy(f => f.Name, StringComparer.Ordinal).ToList();
        var y = b.Fields.Where(f => !(entry && f.Name == "Id")).OrderBy(f => f.Name, StringComparer.Ordinal).ToList();
        return a.Type == b.Type && x.Count == y.Count && x.Zip(y, (f, g) => f.Name == g.Name && Equals(f.Value, g.Value)).All(same => same)
               && a.Children.Length == b.Children.Length && a.Children.Zip(b.Children, (c, d) => SameSpec(c, d, false)).All(same => same);
    }

    // A story entry no longer applies where the tree entry does. Outside the tree's hours it stays as it was; within them
    // it's kept once for each way of not being the tree's case: a chapter the tree isn't on, or one of its conditions turned
    // round (none that can't hold along with the story's own). False when a condition can't be turned round.
    private static bool Cut(Placed story, TreeMade tree, List<TreeCheck> theirs)
    {
        var ways = new List<Condition[]>();
        if (tree.Chapters != null) ways.Add(tree.Chapters.Select(chapter => NotChapter(chapter)).ToArray());
        foreach (TreeCondition condition in tree.Facts)
        {
            if (condition.No == null)
            {
                TreeError($"{tree.Id} can't override {story.Id}: one of its conditions has no opposite, so give it a priority instead");
                return false;
            }
            ways.Add(new[] { condition.No });
        }
        ways = ways.Where(way => !Checks(Under(way, Node<ScheduleEntryModifier>())).checks.Any(a => theirs.Any(b => Contradict(a, b)))).ToList();

        int at = s_Placed.IndexOf(story), from = Math.Max(story.From, tree.From), to = Math.Min(story.To, tree.To);
        var pieces = new List<Placed>();
        if (story.From < from) pieces.Add(Piece(story, story.From, from, story.Spec));
        pieces.AddRange(ways.Select(way => Piece(story, from, to, Under(way, story.Spec))));
        if (to < story.To) pieces.Add(Piece(story, to, story.To, story.Spec));

        // a piece checks more than the entry did, so it may now beat one that used to beat it
        int was = Checks(story.Spec).priority;
        var beaten = new HashSet<string>();
        foreach (Placed piece in pieces.Where(piece => piece.Spec != story.Spec))
        {
            List<TreeCheck> mine = Checks(piece.Spec).checks;
            foreach (Placed other in s_Placed.Where(o => o != story && o.Role == story.Role && o.From < piece.To && o.To > piece.From))
            {
                (int priority, List<TreeCheck> checks) = Checks(other.Spec);
                if (checks.Any(a => mine.Any(b => Contradict(a, b)))) continue;
                bool earlier = s_Placed.IndexOf(other) < at;
                bool Beats(List<TreeCheck> them) => Outranks(priority, checks, was, them) || earlier && !Outranks(was, them, priority, checks);
                if (Beats(theirs) && !Beats(mine)) beaten.Add(other.Id);
            }
        }
        if (beaten.Count > 0)
            TreeWarning($"cutting {story.Id} for {tree.Id} has it win over {string.Join(", ", beaten)}, which used to win: drop it from overrides or give {tree.Id} a priority");
        s_Placed.RemoveAt(at);
        s_Placed.InsertRange(at, pieces);
        return true;
    }

    // "yields": the tree entry no longer applies where the story entries it yields to do. Each entry it made is kept once
    // for each way of being in none of their cases, a case left by turning one of its conditions round.
    private static void Yield(TreeMade tree)
    {
        s_Tree = tree.File;
        var mine = new HashSet<Placed>(tree.Made);
        List<TreeCheck> own = Checks(tree.Made[0].Spec).checks;
        var ways = new List<List<(Condition Condition, TreeCheck Check)>> { new() };
        foreach (string yielded in tree.Yields)
        {
            Placed winner = s_Placed.FirstOrDefault(p => !mine.Contains(p) && p.Role == tree.Who && p.Id == yielded && p.From < tree.To && p.To > tree.From);
            if (winner == null) { TreeError($"{tree.Id} yields to \"{yielded}\", which isn't one of {tree.Who}'s story entries at its hours"); continue; }
            List<(Condition Condition, TreeCheck Check)> turned = Checks(winner.Spec).checks.SelectMany(TurnedAll).ToList();
            if (turned.Count == 0 || turned.Any(t => t.Condition == null))
            {
                TreeError($"{tree.Id} can't yield to {yielded}: it has a condition that can't be turned round, or none at all");
                return;
            }
            ways = ways.SelectMany(way => Past(way, turned)).Where(way => !way.Any(w => own.Any(o => Contradict(w.Check, o))
                || way.Any(other => Contradict(w.Check, other.Check)))).ToList();
        }
        if (ways.Count == 0) TreeWarning($"{tree.Id} never applies: the entries it yields to cover all of its case");

        var pieces = new List<Placed>();
        foreach (Placed made in tree.Made)
        {
            List<Placed> kept = ways.Select(way => Piece(made, made.From, made.To, Under(way.Select(w => w.Condition).ToList(), made.Spec))).ToList();
            int at = s_Placed.IndexOf(made);
            s_Placed.RemoveAt(at);
            s_Placed.InsertRange(at, kept);
            pieces.AddRange(kept);
        }
        tree.Made = pieces;
        Debug.Log($"[Story] {k_RuleTrees}/{s_Tree}: {tree.Id} yields to {tree.Who}'s {string.Join(", ", tree.Yields)}");

        // a way already out of the winner's case stays as it is, else it splits into one per condition turned round
        IEnumerable<List<(Condition Condition, TreeCheck Check)>> Past(List<(Condition Condition, TreeCheck Check)> way,
            List<(Condition Condition, TreeCheck Check)> turned) =>
            way.Any(w => turned.Any(t => t.Check.Equals(w.Check))) ? new[] { way } : turned.Select(t => way.Append(t).ToList());
    }

    // each way a check fails, as a condition and the check it makes: an Int not at a value is below it or past it
    private static IEnumerable<(Condition Condition, TreeCheck Check)> TurnedAll(TreeCheck check)
    {
        if (!(check.Kind == "fact" && check.Compare == NumberCompare.Is && check.What is FactAsset fact && fact.Type == FactType.Int))
        {
            yield return Turned(check);
            yield break;
        }
        if (check.Value > 0f) yield return Made(FactIs((Role)check.Who, fact, check.Value, NumberCompare.Below));
        yield return Made(AtLeast((Role)check.Who, fact, check.Value + 1f));

        (Condition, TreeCheck) Made(Condition condition) => (condition, Checks(condition(Node<ScheduleEntryModifier>())).checks[0]);
    }

    // a check turned round, as a condition and the check it makes; no condition when it can't be
    private static (Condition Condition, TreeCheck Check) Turned(TreeCheck check)
    {
        int chapter = check.Kind == "story" ? Array.IndexOf(Chapter, check.What) : -1;
        Condition turned = check.Kind switch
        {
            "fact" when check.Compare == NumberCompare.Is && (check.Value == 0f || check.Value == 1f) =>
                FactIs((Role)check.Who, (FactAsset)check.What, 1f - check.Value),
            "fact" when check.Compare == NumberCompare.AtLeast => FactIs((Role)check.Who, (FactAsset)check.What, check.Value, NumberCompare.Below),
            "fact" when check.Compare == NumberCompare.Below => AtLeast((Role)check.Who, (FactAsset)check.What, check.Value),
            "heard" => Heard((Role)check.Who, (Song)check.What, !check.Negate),
            "story" when chapter >= 0 => check.Negate ? InChapter(chapter) : NotChapter(chapter),
            _ => null,
        };
        return (turned, turned == null ? default : Checks(turned(Node<ScheduleEntryModifier>())).checks[0]);
    }

    private static Placed Piece(Placed story, int from, int to, Spec spec) =>
        new Placed { From = from, To = to, Role = story.Role, Id = story.Id, Destination = story.Destination, Spec = spec };

    // the Schedule Entry node under an entry's conditions
    private static Spec EntryNode(Spec spec)
    {
        while (spec != null && spec.Type != typeof(ScheduleEntryModifier)) spec = spec.Children.FirstOrDefault();
        return spec;
    }

    // an entry's Priority and the values its conditions check
    private static (int priority, List<TreeCheck> checks) Checks(Spec spec)
    {
        var checks = new List<TreeCheck>();
        for (; spec != null && spec.Type != typeof(ScheduleEntryModifier); spec = spec.Children.FirstOrDefault())
        {
            if (spec.Type == typeof(WaitModifier)) continue;
            bool negate = FieldOf(spec, "Negate") is true;
            if (spec.Type == typeof(WhenModifier) && FieldOf(spec, "Fact") != null)
                checks.Add(new TreeCheck("fact", FieldOf(spec, "Who"), FieldOf(spec, "Fact"), FieldOf(spec, "FactCompare") is NumberCompare compare ? compare : NumberCompare.Is,
                    FieldOf(spec, "FactValue") is float value ? value : 1f));
            else if (spec.Type == typeof(WhenModifier) && FieldOf(spec, "StorylineIs") != null)
                checks.Add(new TreeCheck("story", FieldOf(spec, "Who"), FieldOf(spec, "StorylineIs"), negate: negate));
            else if (spec.Type == typeof(WhenHeardModifier))
                checks.Add(new TreeCheck("heard", FieldOf(spec, "Who"), FieldOf(spec, "Song"), negate: negate));
            else checks.Add(new TreeCheck("other"));
        }
        return (EntryNode(spec) is Spec entry && FieldOf(entry, "Priority") is int priority ? priority : 0, checks);
    }

    private static object FieldOf(Spec spec, string name) => spec.Fields.FirstOrDefault(field => field.Name == name).Value;

    // whether the two can't both hold
    private static bool Contradict(TreeCheck a, TreeCheck b)
    {
        if (a.Kind != b.Kind || !Equals(a.Who, b.Who)) return false;
        return a.Kind switch
        {
            "story" => Equals(a.What, b.What) ? a.Negate != b.Negate : !a.Negate && !b.Negate,
            "heard" => Equals(a.What, b.What) && a.Negate != b.Negate,
            "fact" => Equals(a.What, b.What) && !new[] { a.Value, b.Value, Mathf.Min(a.Value, b.Value) - 1f }.Any(v => Holds(a, v) && Holds(b, v)),
            _ => false,
        };

        bool Holds(TreeCheck check, float v) =>
            check.Compare == NumberCompare.Is ? v == check.Value : check.Compare == NumberCompare.AtLeast ? v >= check.Value : v < check.Value;
    }

    // as the rules rank entries: Priority, then storylines checked (not "not in"), then values checked; a tie goes to the story
    private static bool Outranks(int priority, List<TreeCheck> own, int theirPriority, List<TreeCheck> theirs)
    {
        int Weight(List<TreeCheck> checks) => checks.Count(check => check.Kind == "story" && !check.Negate);
        if (priority != theirPriority) return priority > theirPriority;
        if (Weight(own) != Weight(theirs)) return Weight(own) > Weight(theirs);
        return own.Count > theirs.Count;
    }

    // "to" with its walking and arrived lines, or "route": stops in turn, each "navpoint", [navpoint, walking, arrived] or
    // { to, walking, arrived }, the last one where the entry stays
    private static bool TryRoute(JObject entry, Role who, string id, out List<(string Spot, TreeAutos Walking, TreeAutos Arrived)> stops)
    {
        stops = new List<(string, TreeAutos, TreeAutos)>();
        if (!(entry["route"] is JArray route))
        {
            if (!TryAutolines(entry["walking"], who, id, out var walking) || !TryAutolines(entry["arrived"], who, id, out var arrived)) return false;
            stops.Add((entry["to"] == null ? null : TreeSpot((string)entry["to"]), walking, arrived));
            return true;
        }
        if (entry["to"] != null || entry["walking"] != null || entry["arrived"] != null)
            TreeWarning($"{id} has a route, so its own to, walking and arrived are left out: put them on the route's last stop");
        foreach (JToken stop in route)
        {
            (JToken spot, JToken walking, JToken arrived) = stop switch
            {
                JObject o => (o["to"], o["walking"], o["arrived"]),
                JArray a => (a.Count > 0 ? a[0] : null, a.Count > 1 ? a[1] : null, a.Count > 2 ? a[2] : null),
                _ => (stop, (JToken)null, (JToken)null),
            };
            if (string.IsNullOrEmpty((string)spot)) { TreeError($"{id}'s route has a stop with no navpoint: {stop.ToString(Formatting.None)}"); return false; }
            if (!TryAutolines(walking, who, id, out var walks) || !TryAutolines(arrived, who, id, out var arrives)) return false;
            stops.Add((TreeSpot((string)spot), walks, arrives));
        }
        if (stops.Count > 0) return true;
        TreeError($"{id}'s route has no stops");
        return false;
    }

    // walking lines start with the entry and are said over whatever else it says
    private static Spec[] Walking(Role who, TreeAutos autos) =>
        TreeTimelines(autos.Paced("talk")).Select(pair => autos.Say(pair.Key == who ? Role.Default : pair.Key, pair.Value, AutoSayMode.Reply,
            ChatterStart.Whenever, 1)).ToArray();

    // arrived lines, once it's there
    private static Spec[] Arrived(Role who, TreeAutos autos) =>
        TreeTimelines(autos.Paced("talk")).Select(pair => pair.Key == who
            ? autos.Say(Role.Default, pair.Value, AutoSayMode.Reply, ChatterStart.OnArrival, 1)
            : Ready(who)(autos.Say(pair.Key, pair.Value, AutoSayMode.Reply, ChatterStart.Whenever, 1))).ToArray();

    // a body's { "auto": ... }: Say Autos as the builder's Auto, one per speaker, the host's as itself
    private static Spec[] Autos(Role who, TreeAutos autos) =>
        TreeTimelines(autos.Paced("talk")).Select(pair => autos.Say(pair.Key == who ? Role.Default : pair.Key, pair.Value, AutoSayMode.Default,
            ChatterStart.OnArrival, 1)).ToArray();

    // a talk's hush: muttered on its spot until the talk is heard, round and round, as the builder's Hush: each line 2.5
    // seconds unless given, then a 4 second pause; pace, gap and loops change that, e.g. for a speech said once
    private static Spec Mutters(Role who, TreeAutos autos, string talkId)
    {
        if (autos.Lines.Count == 0) return null;
        if (autos.Lines.Any(line => line.Who != null && line.Who != who))
            TreeWarning($"{talkId}'s hush has lines for someone else: {who}, who hosts it, mutters them all");
        string said = string.Join("\n", autos.Paced("hush", 4f).Select(line => line.Who == null ? Pause(line.Seconds) : Said(line.Text, line.Seconds)));
        return autos.Say(Role.Default, said, AutoSayMode.Default, ChatterStart.OnArrival, -1);
    }

    // a body's { "timer": 40, "fragments": [...], "closing": [...] }, as the builder's TimerLines: the fragments spread over
    // the seconds, then the closing lines 2 seconds each
    private static string TimerText(float seconds, string[] said, string[] closing)
    {
        var parts = new List<string>();
        float left = seconds - closing.Length * 2f;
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

    // "body": nodes put in the entry as the builder would, for what the fields above don't say. Each is { "auto": autolines },
    // { "timer": seconds, "fragments": [...], "closing": [...], "sets": [...] }, { "talk": { id, gate, lines, songs, after } }
    // with no hush or wait twin, { "sets": [...] } set as it begins, { "hush": autolines } muttered round and round as a talk's
    // hush, { "scene": { id, lines, sets } } said aloud in turn, or { "if": [conditions], "do": [nodes] }, e.g. "ready Who"
    // for once it's there
    private static bool TryBody(JToken token, Role who, int from, int to, string destination, string id, out List<Spec> nodes)
    {
        nodes = new List<Spec>();
        foreach (JToken item in token as JArray ?? new JArray())
        {
            if (!(item is JObject node)) { TreeError($"{id}'s body has something that isn't a node: {item.ToString(Formatting.None)}"); return false; }
            if (node["auto"] != null)
            {
                if (!TryAutolines(node["auto"], who, id, out TreeAutos autos)) return false;
                nodes.AddRange(Autos(who, autos));
            }
            else if (node["timer"] != null)
            {
                if (!TryAutolines(node["fragments"], who, id, out TreeAutos fragments) || !TryAutolines(node["closing"], who, id, out TreeAutos closing)
                    || !TryTreeSets(node["sets"], out Spec[] after)) return false;
                string said = TimerText((float)node["timer"], fragments.Lines.Where(line => line.Who != null).Select(line => line.Text).ToArray(),
                    closing.Lines.Where(line => line.Who != null).Select(line => line.Text).ToArray());
                // with sets, as the builder's Timer: an autosay-only conversation, the entry's one, its sets once it's said
                nodes.Add(after.Length > 0 ? AutoOnly((string)node["id"] ?? id, said, after) : Auto(Role.Default, said, 1));
            }
            else if (node["autoOnly"] != null)
            {
                // as the builder's AutoOnly and After: the host's lines said once, then the sets; "id" names the conversation
                if (!TryAutolines(node["autoOnly"], who, id, out TreeAutos lines) || !TryTreeSets(node["sets"], out Spec[] then)) return false;
                if (lines.Lines.Any(line => line.Who != null && line.Who != who)) TreeWarning($"{id}'s autoOnly has lines for someone else: {who} says them all");
                string text = string.Join("\n", lines.Paced("talk").Select(line => line.Who == null ? Pause(line.Seconds) : Said(line.Text, line.Seconds)));
                nodes.Add(AutoOnly((string)node["id"] ?? id, text, then));
            }
            else if (node["sets"] != null)
            {
                if (!TryTreeSets(node["sets"], out Spec[] sets)) return false;
                nodes.Add(Cue(sets));
            }
            else if (node["scene"] is JObject scene)
            {
                // as the builder's Scene: its lines said aloud by their speakers in turn, the others once the host is there, then its
                // sets. "id" names the conversation; "pace": seconds a line, 0 as long as each takes to read, -1 at bubble pace;
                // "lead": seconds before it starts; "onScreen": only once the camera can see it
                string sceneId = (string)scene["id"] ?? id;
                if (!TryTreeLines(scene["lines"], sceneId + "-t", who, out string[] voiced) || !TryTreeSets(scene["sets"], out Spec[] once)) return false;
                nodes.Add(Staged(who, from, to, null, sceneId, voiced, (float?)scene["pace"] ?? 0f, (float?)scene["lead"] ?? 0f,
                    (bool?)scene["onScreen"] ?? false, once));
            }
            else if (node["sound"] != null) nodes.Add(Cue(Sound((string)node["sound"])));
            else if (node["scripted"] != null)
            {
                if (!(TreeScripted((string)node["scripted"]) is ScriptedEvent scripted)) return false;
                nodes.Add(Cue(Scripted(scripted)));
            }
            else if (node["hush"] != null)
            {
                if (!TryAutolines(node["hush"], who, id, out TreeAutos hush)) return false;
                nodes.Add(Mutters(who, hush, id));
            }
            else if (node["talk"] is JObject spoken)
            {
                TreeTalkParts talk = ReadTreeTalk(spoken, id, who);
                if (talk == null) return false;
                if (talk.Hush != null || talk.Then != null) TreeWarning($"{id}'s body talk {talk.Id} leaves out its hush and then: put them in the body");
                Spec spoken2 = Talk(who, from, to, destination, talk.Id, talk.Gate, talk.AutoStarts, talk.Lines, talk.After);
                nodes.Add(talk.Wait > 0f ? Delayed(talk.Wait, spoken2) : spoken2);
            }
            else if (node["if"] != null)
            {
                if (!TryConditions(node["if"], out List<TreeCondition> when) || !TryBody(node["do"], who, from, to, destination, id, out List<Spec> inner)) return false;
                nodes.AddRange(inner.Select(spec => Under(when.Select(condition => condition.Yes).ToList(), spec)));
            }
            else { TreeError($"{id}'s body has a node it can't read: {item.ToString(Formatting.None)}"); return false; }
        }
        return true;
    }

    // a talk's "songs": [{ "song": id, "replies": [lines], "sets": [...] }], as the builder's OnSong: the replies said by
    // their speakers, each 3.5 seconds unless given, then the sets. "herring": true, as its Herring: a wrong song that costs
    // coherence, isn't heard by anyone and leaves the bubble to the others
    private static bool TrySongs(JToken token, Role who, string id, out Spec[] songs)
    {
        songs = null;
        var made = new List<Spec>();
        foreach (JToken item in token as JArray ?? new JArray())
        {
            if (!(item is JObject sung) || !(TreeSong((string)sung["song"]) is Song song)) { TreeError($"{id}: a song reaction has no song id it can read"); return false; }
            if (!TryAutolines(sung["replies"], who, id, out TreeAutos replies) || !TryTreeSets(sung["sets"], out Spec[] sets)) return false;
            Spec[] said = TreeTimelines(replies.Lines.Select(line => (line.Who, line.Text, line.Timed || line.Who == null ? line.Seconds : Reply, line.Timed)).ToList())
                .Select(pair => Auto(pair.Key, pair.Value, 1, AutoSayMode.Reply, ChatterStart.Whenever)).ToArray();
            made.Add((bool?)sung["herring"] ?? false
                ? Node<OnSongModifier>(Fields(("Song", song), ("MakeLastLineCanReply", false), ("AllListenersHear", false), ("LoseCoherence", true)),
                    said.Concat(sets).ToArray())
                : OnSong(song, said.Concat(sets).ToArray()));
        }
        songs = made.ToArray();
        return true;
    }

    // lines said while it stays, as an autosay timer that lasts at least atLeast seconds and through everyone's lines: the
    // host's part, and the others' Say Autos
    private static (string own, Spec[] others) Staying(Role who, TreeAutos autos, float atLeast, Func<Spec, Spec> wrap, string id)
    {
        if (autos.Optioned) TreeWarning($"{id}'s lines while it stays run as a timer, so their mode, starts, loops and onScreen are left out");
        List<(Role? Who, string Text, float Seconds, bool Timed)> lines = autos.Paced("talk");
        Dictionary<Role, string> said = TreeTimelines(lines);
        float covered = lines.Take(lines.FindLastIndex(line => line.Who == who) + 1).Sum(line => line.Seconds);
        string own = (said.TryGetValue(who, out string mine) ? mine + "\n" : "")
                     + Pause(Mathf.Max(0.1f, Mathf.Max(atLeast, lines.Sum(line => line.Seconds)) - covered));
        Spec[] others = said.Where(pair => pair.Key != who)
            .Select(pair => wrap(Auto(pair.Key, pair.Value, 1, AutoSayMode.Reply, ChatterStart.Whenever))).ToArray();
        return (own, others);
    }

    private sealed class TreeTalkParts
    {
        public string Id;
        public string[] Lines;
        public Spec Hush, Then;
        public Spec[] After;
        public Condition[] Gate; // "gate": conditions on the conversation itself, e.g. "from chapter 1"; null for none
        public bool AutoStarts;
        public bool WaitEntry; // "waitEntry": false, no _Wait twin, as the builder's plain Entry with a Talk
        public float Wait;     // "wait": seconds after it's there before the talk can start, as a Wait above the builder's Talk
    }

    // read before any entry is made, so a talk with an error skips its whole entry instead of leaving half a route
    private static TreeTalkParts ReadTreeTalk(JObject talk, string id, Role who)
    {
        string talkId = (string)talk["id"];
        if (string.IsNullOrEmpty(talkId)) { TreeError($"{id}'s talk has no id, so {id} is left out"); return null; }
        // then: autolines like hush; one line on its own is read as a list of one
        JToken then = talk["then"] is JObject one && one["lines"] == null || talk["then"]?.Type == JTokenType.String ? new JArray(talk["then"]) : talk["then"];
        if (!TryTreeLines(talk["lines"], talkId + "-t", who, out string[] lines) || !TryAutolines(talk["hush"], who, talkId, out TreeAutos hush)
            || !TryAutolines(then, who, talkId, out TreeAutos heard) || !TryTreeSets(talk["after"], out Spec[] after)
            || !TryConditions(talk["gate"], out List<TreeCondition> gate) || !TrySongs(talk["songs"], who, talkId, out Spec[] songs))
        {
            TreeError($"{id} is left out, since its talk {talkId} has an error");
            return null;
        }
        if (lines.Length == 0) { TreeError($"talk {talkId} has no lines, so {id} is left out"); return null; }
        // "onStart": [{ "sound": FMOD path, "delay": seconds }], played as the player starts it
        List<JObject> sounds = (talk["onStart"] as JArray ?? new JArray()).OfType<JObject>().ToList();
        if (sounds.Any(sound => string.IsNullOrWhiteSpace((string)sound["sound"])))
        {
            TreeError($"talk {talkId} has an onStart with no sound, so {id} is left out");
            return null;
        }
        Spec[] starting = sounds.Select(sound => SoundOnStart((string)sound["sound"], (float?)sound["delay"] ?? 0f)).ToArray();
        return new TreeTalkParts
        {
            Id = talkId, Lines = lines, Hush = Mutters(who, hush, talkId), Then = Mutters(who, heard, talkId), After = songs.Concat(after).Concat(starting).ToArray(),
            Gate = gate.Count > 0 ? gate.Select(condition => condition.Yes).ToArray() : null, AutoStarts = (bool?)talk["autoStarts"] ?? false,
            WaitEntry = (bool?)talk["waitEntry"] ?? true, Wait = (float?)talk["wait"] ?? 0f,
        };
    }

    // as TalkEntry: the talk's entry, then the same spot without it for while its partners aren't due nearby. As Heedful:
    // its hush until it's been heard, its then lines after
    private static void TreeTalk(TreeTalkParts talk, string id, Role who, int from, int to, string destination, Condition[] when, Spec[] walk,
        Spec[] waiting, float wait)
    {
        Spec[] talking = Heedful(who, from, to, destination, talk.Id, talk.Hush, talk.Gate, talk.AutoStarts, talk.Lines, talk.After, null);
        if (talk.Then != null)
        {
            FactAsset heard = Fact($"Story_Heard_{talk.Id}", FactType.Bool);
            talking = new[]
            {
                talk.Hush == null ? null : Under(If(No(who, heard)), talk.Hush), Under(If(Yes(who, heard)), talk.Then),
                Talk(who, from, to, destination, talk.Id, talk.Gate, talk.AutoStarts, talk.Lines, talk.After.Append(Set(who, heard)).ToArray()),
            };
        }
        if (talk.Wait > 0f) talking[talking.Length - 1] = Delayed(talk.Wait, talking[talking.Length - 1]);
        AddEntry(who, from, to, id, destination, when, true, null, walk.Concat(talking).ToArray(), wait: wait);
        if (talk.WaitEntry) AddEntry(who, from, to, id + "_Wait", destination, when, true, null, waiting, wait: wait);
    }

    // ---------------------------------------------------------------- lines

    // { "speaker", "text", "seconds", "journal": title, "where": note, "song": id }, { "line": ID }, the short
    // { "Speaker": text, ... }, "Speaker: text|4" or "@ID"; null when it can't be read
    private static string TreeLine(JToken item, string id, Role host)
    {
        string speaker, text, journal = null, where = null, song = null;
        float? given = null;
        bool byText = false; // "journal": true, a journal bubble titled by its own text
        if (item is JObject said)
        {
            if (said["line"] != null) return KnownLine((string)said["line"], id);
            if (said["speaker"] != null) (speaker, text) = ((string)said["speaker"], (string)said["text"] ?? "");
            else
            {
                JProperty spoken = said.Properties().FirstOrDefault(property => TryWho(property.Name, out _));
                if (spoken == null) { TreeError($"{id} names no speaker: {item.ToString(Formatting.None)}"); return null; }
                (speaker, text) = (spoken.Name, (string)spoken.Value);
            }
            if (!TryWho(speaker, out _)) { TreeError($"{id}: \"{speaker}\" isn't a role"); return null; }
            JToken journaled = said["journal"];
            byText = journaled?.Type == JTokenType.Boolean && (bool)journaled;
            journal = journaled?.Type == JTokenType.String ? (string)journaled : null;
            (where, song, given) = ((string)said["where"], (string)said["song"], (float?)said["seconds"]);
        }
        else
        {
            string written = (string)item ?? "";
            if (written.StartsWith("@")) return KnownLine(written.Substring(1), id);
            if (!TrySpeaker(written, host, id, out speaker, out text)) return null;
        }
        string titled = song == null ? null : ScriptTitle(TreeSong(song));
        if (song != null && titled == null) return null;
        (string untimed, float timed) = Timed(text);
        var line = new Line
        {
            id = id, speaker = speaker, text = WithKeys(untimed), seconds = given ?? timed, delivery = "",
            bubble = journal != null || byText ? "Journal" : song != null ? "Song" : speaker == "Devil" ? "Devil" : "Normal",
            reward = song != null ? "Gets: " + titled : "", result = journal != null ? "Journal: " + Untagged(journal) : "",
            where = where == null ? null : Untagged(where),
        };
        // the same talk written again, e.g. a copy for another chapter, shares its lines
        if (s_Lines.TryGetValue(id, out Line known))
        {
            if (known.speaker == line.speaker && known.text == line.text && known.seconds == line.seconds && known.bubble == line.bubble
                && known.reward == line.reward && known.result == line.result && known.where == line.where) return id;
            TreeError($"{id} is already a line that says otherwise: give the talk another id, or write its lines the same");
            return null;
        }
        s_Lines[id] = line;
        s_Order.Add(id);
        return id;
    }

    private static string KnownLine(string id, string at)
    {
        if (s_Lines.ContainsKey(id)) return id;
        TreeError($"{at} names @{id}, which isn't a line");
        return null;
    }

    // "Speaker: text" with a role, or the host's when there's no "Name:" before it
    private static bool TrySpeaker(string written, Role host, string id, out string speaker, out string text)
    {
        Match named = Regex.Match(written, @"^\s*([A-Za-z]+(?: [A-Za-z]+)?)\s*:\s*(.*)$");
        (speaker, text) = named.Success ? (named.Groups[1].Value, named.Groups[2].Value) : (host.ToString(), written.Trim());
        if (TryWho(speaker, out _)) return true;
        TreeError($"{id}: \"{speaker}\" isn't a role");
        return false;
    }

    private static bool TryTreeLines(JToken token, string prefix, Role host, out string[] ids)
    {
        var made = new List<string>();
        foreach (JToken item in token as JArray ?? new JArray())
        {
            string id = TreeLine(item, prefix + (made.Count + 1), host);
            if (id == null) { ids = null; return false; }
            made.Add(id);
        }
        ids = made.ToArray();
        return true;
    }

    // autolines and the Say Auto options they set; left out, each place has its own
    private sealed class TreeAutos
    {
        public readonly List<(Role? Who, string Text, float Seconds, bool Timed)> Lines = new(); // a pause has no Who; Timed: seconds given
        public AutoSayMode? Mode;
        public ChatterStart? Starts;
        public int? Loops;
        public bool? OnScreen;
        public string Pace; // seconds of a line not given them: hush (2.5), talk (reading speed) or bubble (a song bubble's)
        public float? Gap;  // a pause after each line
        public bool Optioned => Mode != null || Starts != null || Loops != null || OnScreen != null;

        public Spec Say(Role role, string lines, AutoSayMode mode, ChatterStart starts, int loops) =>
            Auto(role, lines, Loops ?? loops, Mode ?? mode, Starts ?? starts, OnScreen ?? false);

        // the lines with their seconds by the pace, the usual one unless it sets its own, and the gap after each
        public List<(Role? Who, string Text, float Seconds, bool Timed)> Paced(string usual, float usualGap = 0f)
        {
            var paced = new List<(Role? Who, string Text, float Seconds, bool Timed)>();
            float gap = Gap ?? usualGap;
            foreach (var line in Lines)
            {
                float seconds = line.Timed || line.Who == null ? line.Seconds
                    : (Pace ?? usual) switch { "hush" => 2.5f, "bubble" => BubbleSeconds(line.Text), _ => Seconds(line.Text) };
                paced.Add((line.Who, line.Text, seconds, line.Timed));
                if (line.Who != null && gap > 0f) paced.Add((null, null, gap, true));
            }
            return paced;
        }
    }

    // autolines: a list, or { "lines": [...], "mode": "Reply", "starts": "OnArrival", "loops": -1, "onScreen": true }. Each
    // line is "Speaker: text|4", "text" (the host's), "|4" (a pause), "@ID", or { "speaker", "text", "seconds" },
    // { "pause": 4 }, { "line": ID }
    private static bool TryAutolines(JToken token, Role host, string id, out TreeAutos autos)
    {
        autos = new TreeAutos();
        JToken items = token;
        if (token is JObject options)
        {
            items = options["lines"];
            if (!TryOption(options["mode"], id, "mode", out autos.Mode) || !TryOption(options["starts"], id, "starts", out autos.Starts)) return false;
            autos.Loops = (int?)options["loops"];
            autos.OnScreen = (bool?)options["onScreen"];
            autos.Pace = (string)options["pace"];
            autos.Gap = (float?)options["gap"];
            if (autos.Pace != null && autos.Pace != "hush" && autos.Pace != "talk" && autos.Pace != "bubble")
            {
                TreeError($"{id}: pace \"{autos.Pace}\" isn't hush, talk or bubble");
                return false;
            }
        }
        foreach (JToken item in items as JArray ?? new JArray())
        {
            Line line;
            if (item is JObject said)
            {
                if (said["pause"] != null) { autos.Lines.Add((null, null, (float)said["pause"], true)); continue; }
                if (said["line"] != null)
                {
                    if (!(KnownLine((string)said["line"], id) is string known)) return false;
                    line = s_Lines[known];
                }
                else
                {
                    string speaker = (string)said["speaker"] ?? host.ToString();
                    if (!TryWho(speaker, out _)) { TreeError($"{id}: \"{speaker}\" isn't a role"); return false; }
                    (string text, float own) = Timed((string)said["text"]);
                    line = new Line { speaker = speaker, text = WithKeys(text), seconds = (float?)said["seconds"] ?? own };
                }
            }
            else
            {
                string written = (string)item ?? "";
                Match pause = Regex.Match(written, @"^\s*\|\s*(\d+(?:\.\d+)?)\s*$");
                if (pause.Success) { autos.Lines.Add((null, null, float.Parse(pause.Groups[1].Value, CultureInfo.InvariantCulture), true)); continue; }
                if (written.StartsWith("@"))
                {
                    if (!(KnownLine(written.Substring(1), id) is string known)) return false;
                    line = s_Lines[known];
                }
                else
                {
                    if (!TrySpeaker(written, host, id, out string speaker, out string text)) return false;
                    (string untimed, float own) = Timed(text);
                    line = new Line { speaker = speaker, text = WithKeys(untimed), seconds = own };
                }
            }
            autos.Lines.Add((SpeakerOf(line), line.text, line.seconds > 0f ? line.seconds : Seconds(line.text), line.seconds > 0f));
        }
        return true;
    }

    // an enum option by name, any case; left out is fine
    private static bool TryOption<T>(JToken token, string id, string name, out T? value) where T : struct, Enum
    {
        value = null;
        if (token == null) return true;
        if (Enum.TryParse((string)token, true, out T read)) { value = read; return true; }
        TreeError($"{id}: {name} \"{token}\" isn't one of {string.Join(", ", Enum.GetNames(typeof(T)))}");
        return false;
    }

    // each speaker's Say Auto: its own lines, a pause through everyone else's and the pauses
    private static Dictionary<Role, string> TreeTimelines(List<(Role? Who, string Text, float Seconds, bool Timed)> lines) =>
        lines.Where(line => line.Who != null).Select(line => line.Who.Value).Distinct().ToDictionary(role => role, role =>
            string.Join("\n", lines.Take(lines.FindLastIndex(line => line.Who == role) + 1)
                .Select(line => line.Who == role ? Said(line.Text, line.Seconds) : Pause(line.Seconds))));

    // a trailing |4: the line stays up 4 seconds
    private static (string text, float seconds) Timed(string text)
    {
        Match timed = Regex.Match(text ?? "", @"\|\s*(\d+(?:\.\d+)?)\s*$");
        return timed.Success
            ? (text.Substring(0, timed.Index).TrimEnd(), float.Parse(timed.Groups[1].Value, CultureInfo.InvariantCulture))
            : (text ?? "", 0f);
    }

    // the pause menu shows journal titles as plain text, so Text Animator's tags come off them
    private static string Untagged(string text) => Regex.Replace(text, "<[^>]*>", "");

    // ---------------------------------------------------------------- conditions, sets, hours and spots

    // "onChapters": [1, 2, 3], in any of them: one chapter is that chapter, several are the chapters it isn't
    private static bool TryChapters(JToken token, out List<TreeCondition> conditions, out int[] on)
    {
        conditions = new List<TreeCondition>();
        on = null;
        if (token == null) return true;
        if (!(token is JArray list) || list.Count == 0
            || list.Any(chapter => chapter.Type != JTokenType.Integer || (int)chapter < 0 || (int)chapter >= Chapter.Length))
        {
            TreeError($"onChapters {token.ToString(Formatting.None)} isn't a list of chapters from 0 to {Chapter.Length - 1}");
            return false;
        }
        on = list.Select(chapter => (int)chapter).Distinct().ToArray();
        if (on.Length == 1) conditions.Add(new TreeCondition(InChapter(on[0]), NotChapter(on[0])));
        else conditions.AddRange(Enumerable.Range(0, Chapter.Length).Except(on).Select(chapter => new TreeCondition(NotChapter(chapter), null)));
        return true;
    }

    private static bool TryConditions(JToken token, out List<TreeCondition> conditions)
    {
        conditions = new List<TreeCondition>();
        foreach (JToken item in token as JArray ?? new JArray())
        {
            string written = item is JObject spelled ? Spelled(spelled) : (string)item;
            if (written != null && TryCondition(written.Trim(), conditions)) continue;
            TreeError($"can't read the condition {item.ToString(Formatting.None)}");
            return false;
        }
        return true;
    }

    // the long form as the short one: { who, fact, is | atLeast | below }, { who, heard, not }, { has }, { lacks }, { chapter }
    private static string Spelled(JObject c)
    {
        string who = (string)c["who"];
        if (c["fact"] != null)
        {
            string fact = $"{who}.{c["fact"]}";
            if (c["atLeast"] != null) return $"{fact} >= {Number((float)c["atLeast"])}";
            if (c["below"] != null) return $"{fact} < {Number((float)c["below"])}";
            JToken value = c["is"];
            return value == null || value.Type == JTokenType.Boolean ? ((bool?)value ?? true ? fact : "!" + fact) : $"{fact} = {Number((float)value)}";
        }
        if (c["heard"] != null) return $"{who} {((bool?)c["not"] ?? false ? "!" : "")}heard {c["heard"]}";
        if (c["has"] != null) return $"has {c["has"]}";
        if (c["lacks"] != null) return $"lacks {c["lacks"]}";
        return c["chapter"] != null ? $"chapter {c["chapter"]}" : null;
    }

    // "chapter 1", "not chapter 0", "from chapter 1", "Who.Fact", "!Who.Fact", "Who.Fact >= 2" (= <), "Who heard Song",
    // "Who !heard Song", "has Song", "lacks Song", "ready Who", "from 8:30pm", "closing"
    private static bool TryCondition(string c, List<TreeCondition> into)
    {
        Match m;
        if (c == "closing") return Add(Closing(), null);
        if ((m = Regex.Match(c, @"^(not |from )?chapter (\d)$")).Success)
        {
            int chapter = int.Parse(m.Groups[2].Value);
            if (chapter >= Chapter.Length) return false;
            if (m.Groups[1].Value == "from ") into.AddRange(FromChapter(chapter).Select(each => new TreeCondition(each, null)));
            else if (m.Groups[1].Value == "not ") into.Add(new TreeCondition(NotChapter(chapter), InChapter(chapter)));
            else into.Add(new TreeCondition(InChapter(chapter), NotChapter(chapter)));
            return true;
        }
        if ((m = Regex.Match(c, @"^ready (.+)$")).Success) return TryWho(m.Groups[1].Value, out Role ready) && Add(Ready(ready), null);
        // the player's distance to a spot, e.g. "away ByKing 7": 7 meters or more from it, "near ByKing 7": less
        if ((m = Regex.Match(c, @"^(away|near) (.+) (\d+(?:\.\d+)?)$")).Success)
        {
            string spot = TreeSpot(m.Groups[2].Value);
            float meters = float.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);
            return m.Groups[1].Value == "away" ? Add(Away(spot, meters), Near(spot, meters)) : Add(Near(spot, meters), Away(spot, meters));
        }
        if ((m = Regex.Match(c, @"^from (.+)$")).Success)
            return TryClock(m.Groups[1].Value, out int hour, out int minute) && hour >= FirstHour && hour < LastHour && Add(From(hour, minute), null);
        if ((m = Regex.Match(c, @"^(has|lacks) (.+)$")).Success)
        {
            if (!(TreeSong(m.Groups[2].Value) is Song held)) return false;
            return m.Groups[1].Value == "has" ? Add(Has(held), Lacks(held)) : Add(Lacks(held), Has(held));
        }
        if ((m = Regex.Match(c, @"^(.+?) (!?)heard (.+)$")).Success)
        {
            if (!TryWho(m.Groups[1].Value, out Role listener) || !(TreeSong(m.Groups[3].Value) is Song song)) return false;
            return m.Groups[2].Value == "!" ? Add(NotHeard(listener, song), Heard(listener, song)) : Add(Heard(listener, song), NotHeard(listener, song));
        }
        if (!(m = Regex.Match(c, @"^(!?)(.+?)\.(.+?)(?:\s*(>=|<|=)\s*(-?\d+(?:\.\d+)?))?$")).Success
            || !TryWho(m.Groups[2].Value, out Role who)) return false;
        bool not = m.Groups[1].Value == "!";
        string compare = m.Groups[4].Value;
        if (not && compare != "") return false;
        float value = compare == "" ? 1f : float.Parse(m.Groups[5].Value, CultureInfo.InvariantCulture);
        bool flag = compare == "" || compare == "=" && (value == 0f || value == 1f);
        FactAsset fact = TreeFact(m.Groups[3].Value.Trim(), flag ? FactType.Bool : FactType.Int);
        return compare switch
        {
            "" => not ? Add(No(who, fact), Yes(who, fact)) : Add(Yes(who, fact), No(who, fact)),
            "=" => Add(FactIs(who, fact, value), flag ? FactIs(who, fact, 1f - value) : null),
            ">=" => Add(AtLeast(who, fact, value), FactIs(who, fact, value, NumberCompare.Below)),
            _ => Add(FactIs(who, fact, value, NumberCompare.Below), AtLeast(who, fact, value)),
        };

        bool Add(Condition yes, Condition no)
        {
            into.Add(new TreeCondition(yes, no));
            return true;
        }
    }

    // "set Who.Fact", "set Who.Fact = 2", "clear Who.Fact", "state Who Sad" (an emotion) / "state Who Drunk" (a drunk
    // level), or { "who", then state fields by name: "activity": "None", "emotion", "drunk", "fact" with "value"... }
    private static bool TryTreeSets(JToken token, out Spec[] sets)
    {
        var made = new List<Spec>();
        sets = null;
        foreach (JToken item in token as JArray ?? new JArray())
        {
            if (item is JObject chaptered && chaptered["chapter"] != null)
            {
                int chapter = (int)chaptered["chapter"];
                if (chapter < 0 || chapter >= Chapter.Length) { TreeError($"a set's chapter {chapter} isn't one"); return false; }
                made.Add(SetChapter(chapter));
                continue;
            }
            // "restart": true, or { "chapter": "Act 3", "chapterName": "..." }, the title shown as the new day fades in the first time
            if (item is JObject restarting && restarting["restart"] is JToken restart
                && (restart.Type == JTokenType.Object || restart.Type == JTokenType.Boolean && (bool)restart))
            {
                made.Add(restart is JObject act ? Restart((string)act["chapter"] ?? "", (string)act["chapterName"] ?? "") : Restart());
                continue;
            }
            if (item is JObject called && called["scripted"] != null)
            {
                if (!(TreeScripted((string)called["scripted"]) is ScriptedEvent scripted)) return false;
                made.Add(Scripted(scripted));
                continue;
            }
            if (item is JObject played && played["sound"] != null)
            {
                made.Add(Sound((string)played["sound"]));
                continue;
            }
            if (item is JObject spelled)
            {
                if (!TryWho((string)spelled["who"], out Role whose)) { TreeError($"a set has no who it can read: {item.ToString(Formatting.None)}"); return false; }
                if (!TryStateFields(spelled, typeof(SetStateAction), $"{whose}'s set", out var fields)) return false;
                made.Add(Node<SetStateAction>(fields.Prepend(("Who", (object)whose)).Append(("WaitForInteraction", (object)true)).ToArray()));
                continue;
            }
            Match state = Regex.Match((string)item ?? "", @"^state (.+) (\w+)$");
            if (state.Success && TryWho(state.Groups[1].Value, out Role feels))
            {
                if (Enum.TryParse(state.Groups[2].Value, out EmotionalState emotion) && emotion != EmotionalState.NoValue)
                {
                    made.Add(State(feels, emotion));
                    continue;
                }
                if (Enum.TryParse(state.Groups[2].Value, out DrunkLevel drunk) && drunk != DrunkLevel.NoValue)
                {
                    made.Add(State(feels, drunk: drunk));
                    continue;
                }
            }
            Match m = Regex.Match((string)item ?? "", @"^(set|clear) (.+?)\.(.+?)(?:\s*=\s*(-?\d+(?:\.\d+)?))?$");
            if (!m.Success || !TryWho(m.Groups[2].Value, out Role who))
            {
                TreeError($"can't read the set \"{item}\"");
                return false;
            }
            float value = m.Groups[1].Value == "clear" ? 0f : m.Groups[4].Success ? float.Parse(m.Groups[4].Value, CultureInfo.InvariantCulture) : 1f;
            made.Add(Set(who, TreeFact(m.Groups[3].Value.Trim(), value == 0f || value == 1f ? FactType.Bool : FactType.Int), value));
        }
        sets = made.ToArray();
        return true;
    }

    // a Set State's or Set Initial State's fields from json keys named like them, any case: "activity": "None", "emotion":
    // "Sad", "shifgrethorBroken": true, "toStoryline": "Story_Ch2_RoyalAffair"; "fact" with "value" (1 if left out)
    private static bool TryStateFields(JObject state, Type node, string at, out List<(string, object)> fields)
    {
        fields = new List<(string, object)>();
        foreach (JProperty property in state.Properties().Where(p => p.Name != "who" && p.Name != "note" && p.Name != "value"))
        {
            if (property.Name == "fact" && node == typeof(SetStateAction))
            {
                float value = (float?)state["value"] ?? 1f;
                fields.Add(("Fact", TreeFact((string)property.Value, value == 0f || value == 1f ? FactType.Bool : FactType.Int)));
                fields.Add(("FactValue", value));
                continue;
            }
            FieldInfo field = node.GetFields().FirstOrDefault(f => string.Equals(f.Name, property.Name, StringComparison.OrdinalIgnoreCase)
                && f.FieldType.IsGenericType && f.FieldType.GetGenericTypeDefinition() == typeof(BlackboardVariable<>)
                && f.Name != "Who" && f.Name != "Fact" && f.Name != "FactValue" && f.Name != "WaitForInteraction");
            if (field == null)
            {
                TreeError($"{at}: \"{property.Name}\" isn't a field it sets");
                return false;
            }
            Type type = field.FieldType.GetGenericArguments()[0];
            object read = TreeValue(property.Value, type);
            if (read == null)
            {
                TreeError($"{at}: {property.Value.ToString(Formatting.None)} isn't a {type.Name} for {field.Name}");
                return false;
            }
            fields.Add((field.Name, read));
        }
        return true;
    }

    // a json value as a field's type: an enum by name, true/false for an Optional Bool, a storyline by its asset name
    private static object TreeValue(JToken token, Type type)
    {
        if (type == typeof(OptionalBool) && token.Type == JTokenType.Boolean) return (bool)token ? OptionalBool.True : OptionalBool.False;
        if (type.IsEnum)
            return token.Type == JTokenType.String && Enum.GetNames(type).FirstOrDefault(name => string.Equals(name, (string)token,
                StringComparison.OrdinalIgnoreCase)) is string named ? Enum.Parse(type, named) : null;
        if (type == typeof(StorylineAsset) && token.Type == JTokenType.String)
            return AssetDatabase.FindAssets($"t:{nameof(StorylineAsset)} {token}").Select(AssetDatabase.GUIDToAssetPath)
                .Select(AssetDatabase.LoadAssetAtPath<StorylineAsset>).FirstOrDefault(asset => asset != null && asset.name == (string)token);
        if (type == typeof(float) && token.Type is JTokenType.Integer or JTokenType.Float) return (float)token;
        if (type == typeof(bool) && token.Type == JTokenType.Boolean) return (bool)token;
        return null;
    }

    // a Scripted Event asset by its name, e.g. QueenScreamMix
    private static ScriptedEvent TreeScripted(string name)
    {
        ScriptedEvent found = AssetDatabase.FindAssets($"t:{nameof(ScriptedEvent)} {name}").Select(AssetDatabase.GUIDToAssetPath)
            .Select(AssetDatabase.LoadAssetAtPath<ScriptedEvent>).FirstOrDefault(asset => asset != null && asset.name == name);
        if (found == null) TreeError($"no Scripted Event asset named \"{name}\"");
        return found;
    }

    // "overridesSaid": script lines builder rules say outside any entry, e.g. the Queen's calls. Those rules stop in its chapters.
    private static void OverrideSaid(string id, int[] on, JToken listed)
    {
        foreach (string line in (listed as JArray)?.Select(l => (string)l) ?? Enumerable.Empty<string>())
        {
            if (on == null) { TreeError($"{id} overrides what rules say only within its onChapters, and has none"); return; }
            if (!s_Lines.TryGetValue(line, out Line said)) { TreeError($"{id} overrides what's said in \"{line}\", which isn't a script line"); continue; }
            int count = 0;
            for (int i = 0; i < s_Rules.Count; i++)
            {
                if (!Mentions(s_Rules[i].Spec)) continue;
                s_Rules[i] = (s_Rules[i].From, s_Rules[i].To, s_Rules[i].Role, Under(on.Select(chapter => NotChapter(chapter)).ToArray(), s_Rules[i].Spec));
                count++;
            }
            if (count == 0) TreeError($"{id} overrides what's said in {line}, which no builder rule says");
            else Debug.Log($"[Story] {k_RuleTrees}/{s_Tree}: {id} overrides the builder's {count} rule(s) saying {line}");

            bool Mentions(Spec spec) => spec != null && (spec.Fields.Any(field => field.Value is string text && text.Contains(said.text))
                                                         || spec.Children.Any(Mentions));
        }
    }

    // a song by its id (Story_NoMoney), which stays put when its titles change; anything else is an error naming the ids
    private static Song TreeSong(string id)
    {
        id = id?.Trim();
        Song song = s_Songs.Values.FirstOrDefault(known => known.Id == id);
        // a Song asset made by hand, not in the script's songs: taken in like the script's, by its title
        if (song == null && !string.IsNullOrEmpty(id) && AssetFiles.Find<Song>(asset => asset.Id == id) is Song made)
        {
            s_Songs[s_Songs.ContainsKey(made.Title) ? made.Id : made.Title] = made;
            s_HasSong[made] = HasSong(made);
            song = made;
        }
        if (song == null) TreeError($"\"{id}\" isn't a song id: use one of {string.Join(", ", s_Songs.Values.Select(known => known.Id).Distinct())}");
        return song;
    }

    // the title the script gives a song, which a Song line's reward names
    private static string ScriptTitle(Song song) => song == null ? null : s_Songs.First(pair => pair.Value == song).Key;

    // a fact asset by its own name ("Seen Player Build Fire"), else the story's ("Distracted" is Story_Distracted), made if new
    private static FactAsset TreeFact(string name, FactType type) =>
        AssetDatabase.LoadAssetAtPath<FactAsset>($"{k_Facts}/{name}.asset") ?? Fact($"Story_{name}", type);

    // "hours": { "from": 19, "to": 21 }, clock hours; or the older "hours": "7pm-9pm"
    private static bool TryRuleHours(JObject o, out int from, out int to)
    {
        if (!(o["hours"] is JObject hours)) return TryHours((string)o["hours"], out from, out to);
        from = hours["from"]?.Type == JTokenType.Integer ? (int)hours["from"] : 0;
        to = hours["to"]?.Type == JTokenType.Integer ? (int)hours["to"] : 0;
        return from >= FirstHour && to <= LastHour && from < to;
    }

    private static bool TryHours(string text, out int from, out int to)
    {
        from = to = 0;
        string[] ends = (text ?? "").Split('-');
        return ends.Length == 2 && TryClock(ends[0], out from, out int a) && TryClock(ends[1], out to, out int b) && a == 0 && b == 0
               && from >= FirstHour && to <= LastHour && from < to;
    }

    // "8pm", "8:30pm", "20", "20:30", "midnight" or "12am" (24)
    private static bool TryClock(string text, out int hour, out int minute)
    {
        hour = minute = 0;
        text = text.Trim().ToLowerInvariant();
        if (text == "midnight") { hour = 24; return true; }
        Match m = Regex.Match(text, @"^(\d{1,2})(?::(\d\d))?\s*(am|pm)?$");
        if (!m.Success) return false;
        hour = int.Parse(m.Groups[1].Value);
        minute = m.Groups[2].Success ? int.Parse(m.Groups[2].Value) : 0;
        if (m.Groups[3].Value == "pm" && hour < 12) hour += 12;
        else if (m.Groups[3].Value == "am" && hour == 12) hour = 24;
        return minute < 60;
    }

    // a navigation target, a builder spot by its name (NorthTableLeft), or "beside" / "third" one of those
    private static string TreeSpot(string to)
    {
        to = to.Trim();
        string id = to.StartsWith("beside ") ? Beside(Named(to.Substring(7))) : to.StartsWith("third ") ? Third(Named(to.Substring(6))) : Named(to);
        // with the story scene open, a name nobody can walk to is said now, with why
        if (UnityEngine.SceneManagement.SceneManager.GetActiveScene().path == ScenePath
            && !UnityEngine.Object.FindObjectsByType<NavigationTarget>(FindObjectsInactive.Include).Any(target => target.name == id))
            TreeError(GameObject.Find(id) != null
                ? $"\"{id}\" is in the scene but has no NavigationTarget component, so nobody can walk to it"
                : $"the scene has no NavigationTarget named \"{id}\"");
        else if (!File.Exists($"{k_NavigationTargets}/{id}.asset"))
            TreeWarning($"\"{id}\" has no navigation target asset yet, so one is made");
        return id;

        string Named(string name)
        {
            FieldInfo spot = typeof(StoryGraphBuilder).GetField(name.Trim(), BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static);
            return spot?.FieldType == typeof(string) && spot.GetValue(null) is string value ? value : name.Trim();
        }
    }

    private static void TreeError(string message) => Debug.LogError($"[Story] {k_RuleTrees}/{s_Tree}: {message}");
    private static void TreeWarning(string message) => Debug.LogWarning($"[Story] {k_RuleTrees}/{s_Tree}: {message}");
}
