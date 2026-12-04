using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

// Testing shortcut: Tools > Rules > Story Test Start picks the chapter the next Play session of the story scene begins
// in. Once Play has started it sets the Devil's storyline (the chapter) and hands over the songs and journal of the
// earlier chapters (Start With Every Song: all the songs, whatever the chapter). It changes no asset, so there's nothing
// to undo before committing. Editor only, saved per machine.
[InitializeOnLoad]
internal static class StoryTestStart
{
    private const string k_Key = "Story.StartChapter";
    private const string k_Menu = "Tools/Rules/Story Test Start/";
    private const string k_Tutorial = k_Menu + "Tutorial (normal game)";
    private const string k_Chapter1 = k_Menu + "Chapter 1 - Clergy Blues";
    private const string k_Chapter2 = k_Menu + "Chapter 2 - Royal Affair";
    private const string k_Chapter3 = k_Menu + "Chapter 3 - Communist King";
    private const string k_EverySongKey = "Story.StartWithEverySong";
    private const string k_EverySong = k_Menu + "Start With Every Song";

    private static readonly string[] k_Storylines =
        { "Story_Ch0_Tutorial", "Story_Ch1_ClergyBlues", "Story_Ch2_RoyalAffair", "Story_Ch3_CommunistKing" };

    private static int Chapter => Mathf.Clamp(EditorPrefs.GetInt(k_Key, 0), 0, k_Storylines.Length - 1);
    private static bool EverySong => EditorPrefs.GetBool(k_EverySongKey, false);

    static StoryTestStart() => EditorApplication.playModeStateChanged += change =>
    {
        if (change == PlayModeStateChange.ExitingPlayMode) EditorApplication.update -= Apply;
        if (change != PlayModeStateChange.EnteredPlayMode || Chapter == 0) return;
        if (SceneManager.GetActiveScene().path == StoryGraphBuilder.ScenePath) EditorApplication.update += Apply;
    };

    // Waits for the Devil's graph to have registered, so its starting state doesn't replace the chapter set here.
    private static void Apply()
    {
        if (Time.frameCount < 3 || !NpcWorld.Instance.HasRules(Role.Devil) || Player.Runner == null) return;
        EditorApplication.update -= Apply;

        NpcWorld.Instance.Apply(Role.Devil,
            new StateEffect { who = Role.Default, pattern = new StatePattern { storyline = k_Storylines[Chapter] } });
        // by id, which stays put when a song's title is changed by hand
        var given = new List<string>();
        foreach (string id in SongsBefore(Chapter))
        {
            Song song = AssetFiles.Find<Song>(existing => existing.Id == id);
            if (song == null)
            {
                Debug.LogError($"[Story] No song with the id \"{id}\". Rebuild the story graph.");
                continue;
            }
            if (!Player.Runner.progress.songs.Contains(song)) Player.Runner.progress.Give(song, StoryGraphBuilder.SongGiver(id));
            given.Add(song.Title);
        }
        List<JournalEntry> journal = StoryGraphBuilder.JournalBefore(Chapter);
        foreach (JournalEntry entry in journal.Where(entry => !Player.Runner.progress.journal.Exists(had => had.title == entry.title)))
            Player.Runner.progress.journal.Add(entry);
        Debug.Log($"[Story] Test start: {k_Storylines[Chapter]}, with the songs {string.Join(", ", given.Select(t => $"\"{t}\""))} " +
                  $"and {journal.Count} journal notes.");
    }

    // The songs a normal game would have collected before this chapter, or all of them: every song in the script.
    // he's on your side comes from the sober pitch, which only chapter 2 can sober the King for
    private static string[] SongsBefore(int chapter) => EverySong || chapter > 2 ? StoryGraphBuilder.SongIds()
        : chapter == 1 ? new[] { "Story_KnightGirlfriend" }
        : StoryGraphBuilder.SongIds().Where(id => id != "Story_OnYourSide").ToArray();

    [MenuItem(k_Tutorial)] private static void Pick0() => Choose(0);
    [MenuItem(k_Chapter1)] private static void Pick1() => Choose(1);
    [MenuItem(k_Chapter2)] private static void Pick2() => Choose(2);
    [MenuItem(k_Chapter3)] private static void Pick3() => Choose(3);

    [MenuItem(k_Tutorial, true)] private static bool Check0() => Check(k_Tutorial, 0);
    [MenuItem(k_Chapter1, true)] private static bool Check1() => Check(k_Chapter1, 1);
    [MenuItem(k_Chapter2, true)] private static bool Check2() => Check(k_Chapter2, 2);
    [MenuItem(k_Chapter3, true)] private static bool Check3() => Check(k_Chapter3, 3);

    [MenuItem(k_EverySong, false, 2000)] private static void ToggleEverySong() => EditorPrefs.SetBool(k_EverySongKey, !EverySong);

    [MenuItem(k_EverySong, true)]
    private static bool CheckEverySong()
    {
        Menu.SetChecked(k_EverySong, EverySong);
        return !EditorApplication.isPlayingOrWillChangePlaymode;
    }

    private static void Choose(int chapter)
    {
        EditorPrefs.SetInt(k_Key, chapter);
        Debug.Log($"[Story] The next Play session starts in {k_Storylines[chapter]}.");
    }

    private static bool Check(string menu, int chapter)
    {
        Menu.SetChecked(menu, Chapter == chapter);
        return !EditorApplication.isPlayingOrWillChangePlaymode;
    }
}
