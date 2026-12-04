using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

public class SongMenu : MonoBehaviour
{
    [SerializeField] int coherence = 3; // to start with; what's left is in PlayerState, so a rewind gives it back
    [Tooltip("Shown above the jester while it sings. Empty: songs take effect at once, with no performance.")]
    [SerializeField] SongLyrics lyricsPrefab;

    [SerializeField] string AllCoherenceLossMessage = "You Make No Sense";
    [Tooltip("A Devil Fact set to 1 as coherence runs out, before the day starts again. His Facts last through the reset, " +
             "so a rule of his can answer it in the new day, and clear it. Empty: none is set.")]
    [SerializeField] string AllCoherenceLossFact = "Story_AllCoherenceLost";

    private ConversationRunner runner;
    private readonly List<NpcSchedule> listeners = new();
    private bool lost;
    private bool paused;
    private Song failedSong;
    private int startCoherence;
    private CharacterEffects playerEffects;
    private SongMenuView view;
    private SongLyrics lyrics;
    private readonly HashSet<(Role, Song)> sung = new(); // only for NPCs without an InternalState

    public bool IsOpen { get; private set; }
    public bool Sang { get; private set; }
    public bool SangWrong { get; private set; } // sung, but it cost coherence; closing the menu unsung is neither
    public bool Singing { get; private set; }
    public bool PauseMenuOpen => paused;
    public int Coherence => runner != null ? runner.state.coherence : coherence;
    public int StartCoherence => coherence;

    void Start()
    {
        runner = GetComponent<ConversationRunner>();
        startCoherence = runner.state.coherence = coherence;
        playerEffects = GetComponentInChildren<CharacterEffects>();
        view = SongMenuView.Create(runner.BubblePrefab);
        if (playerEffects != null) CoherenceHud.Create(this, playerEffects);
        if (lyricsPrefab == null) return;
        lyrics = Instantiate(lyricsPrefab);
        lyrics.gameObject.SetActive(false);
    }

    // e closes the menu, and out of a conversation pauses like p
    public void OnInteract(InputValue value)
    {
        if (!value.isPressed) return;
        if (!IsOpen) OnPause(value);
        else if (!lost && !Singing) Close();
    }

    public void OnBack(InputValue value)
    {
        if (value.isPressed && paused && !lost) Close();
    }

    public void OnPause(InputValue value)
    {
        if (!value.isPressed || lost) return;
        if (paused) Close();
        else if (!IsOpen && !runner.Listening && CharacterTime.World == TimeState.Running)
        {
            paused = true;
            CharacterTime.SetState(TimeState.Frozen);
            Open((NpcSchedule)null);
        }
    }

    public void Open(NpcSchedule npc, string devilLine = null) => Open(npc != null ? new[] { npc } : null, devilLine);

    // The song is sung to every listener at once and works if any of them reacts to it. No listeners shows the menu to
    // look at only: songs can't be picked. The Devil's line, if any, shows at the top, since the menu covers its bubble.
    public void Open(IReadOnlyList<NpcSchedule> to, string devilLine = null)
    {
        listeners.Clear();
        if (to != null) listeners.AddRange(to);
        Sang = SangWrong = false;
        IsOpen = true;

        bool canSing = listeners.Count > 0;
        if (canSing) Sfx.Play(PlayerSounds.Get.openPerfMenu, transform.position);
        var journal = runner.progress.journal.ConvertAll(note => new SongMenuView.Entry { text = note.title, from = SpeechBubble.NameOf(note.from), icon = SpeechBubble.PortraitOf(note.from) });
        var options = runner.progress.songs.Select((song, i) => new SongMenuView.SongOption
        {
            title = song.Title,
            from = SpeechBubble.NameOf(runner.progress.GiverOf(i)),
            icon = PortraitOf(runner.progress.GiverOf(i)),
            reason = canSing && IsInvalid(song) ? "invalidated" : canSing && AlreadySung(song) ? "already sung" : null,
            pickable = canSing,
        }).ToList();
        view.Show(devilLine, journal, options, index => Choose(runner.progress.songs[index]), paused ? ResetProgress : null);
    }

    private UnityEngine.Sprite PortraitOf(Role role)
    {
        UnityEngine.Sprite portrait = SpeechBubble.PortraitOf(role);
        return portrait == null && role == Role.Devil ? runner.BubblePrefab.ArtOf(BubbleType.Devil).pattern : portrait;
    }

    // the pause menu's Reset Progress: forgets everything taken, heard and kept, then starts over from the start screen,
    // as a win does. the cleared save is written this frame, before the scene loads on the next
    private void ResetProgress()
    {
        Close();
        NpcWorld.Instance.ResetCycle(forgetsDevil: true, forgetsJournal: true);
        Time.timeScale = 1f; // a fast forward would carry over
        SceneManager.LoadScene(gameObject.scene.name);
    }

    // Invalidated by any listener, e.g. sung in front of the one who banned it.
    private bool IsInvalid(Song song) => listeners.Exists(npc => NpcWorld.Instance.IsSongInvalid(song, npc.role));

    private bool AlreadySung(Song song) => listeners.Exists(npc => AlreadySung(npc, song));

    private bool AlreadySung(NpcSchedule npc, Song song) =>
        npc.TryGetComponent(out InternalState state) ? NpcWorld.Instance.AlreadySung(song, state) : sung.Contains((npc.role, song));

    private void Choose(Song song)
    {
        if (Singing || listeners.Count == 0 || IsInvalid(song) || AlreadySung(song)) return;
        Sfx.Play(PlayerSounds.Get.selectPerf, transform.position);
        StartCoroutine(Sing(song));
    }

    // the menu stays open while the jester sings, so the conversation waits and listeners react after
    private IEnumerator Sing(Song song)
    {
        Singing = true;
        view.Hide();
        if (lyrics != null)
        {
            lyrics.Play(song, runner.BubblePrefab.HeadOf(transform));
            if (playerEffects != null) playerEffects.StartPerforming();
            yield return new WaitWhile(() => lyrics.Playing);
            if (playerEffects != null) playerEffects.StopPerforming();
        }
        Singing = false;
        TakeEffect(song);
    }

    // the one whose bubble was answered ends its say: on its mood if the song worked, badly if it cost coherence
    private void TakeEffect(Song song)
    {
        bool worked = Advances(song);
        CharacterVoice.Of(listeners[0])?.Farewell(lost: !worked);
        if (worked)
        {
            failedSong = null;
            Sang = true;
            Close();
            return;
        }

        failedSong = song;
        SangWrong = true;
        runner.state.coherence--;
        lost = Coherence <= 0;
        Sfx.Play(lost ? PlayerSounds.Get.finalCoherenceLoss : PlayerSounds.Get.coherenceLoss, transform.position);
        if (playerEffects != null) playerEffects.LoseCoherence(Coherence, startCoherence);
        if (!lost) Close();
        else
        {
            ShowMessage(AllCoherenceLossMessage);
            StartCoroutine(ResetAfterCaught());
        }
    }

    // The message stays up for PlayerState's Caught Reset Seconds, then the cycle starts again, keeping songs, journal and
    // the Devil's progress. The conversation sung in is dropped first, or it would carry on into the new cycle. Requested
    // like the reset key, so the new cycle's On Players start their talks after the history clock restarts, not on the old one.
    private IEnumerator ResetAfterCaught()
    {
        float seconds = runner.state.caughtResetSeconds > 0f ? runner.state.caughtResetSeconds : 4f;
        yield return new WaitForSecondsRealtime(seconds); // time is paused, and fast forward shouldn't shorten it
        lost = false;
        paused = false;
        failedSong = null;
        view.Hide();
        IsOpen = false;
        runner.Abandon();
        CharacterTime.SetState(TimeState.Running);
        if (!string.IsNullOrEmpty(AllCoherenceLossFact) && NpcWorld.Instance.TryGetNpc(Role.Devil, out InternalState devil))
        {
            devil.data = devil.data.WithFact(AllCoherenceLossFact, 1f);
            NpcWorld.Trace($"coherence ran out, so the Devil's {AllCoherenceLossFact} is set");
        }
        NpcWorld.Instance.RequestReset();
    }

    private void Remember(NpcSchedule npc, Song song)
    {
        if (npc.TryGetComponent(out InternalState state)) state.data = state.data.Heard(song, NpcWorld.Instance.Cycle);
        else sung.Add((npc.role, song));
    }

    // NpcWorld.PlaySong remembers the song on the NPCs with rules that reacted; the others are remembered here. The first
    // listener is the one whose bubble was answered, so its reactions decide whether the song was wrong.
    private bool Advances(Song song)
    {
        List<Role> withRules = listeners.FindAll(npc => npc.followsRules).ConvertAll(npc => npc.role);
        bool advanced = withRules.Count > 0 && NpcWorld.Instance.PlaySong(song, withRules, listeners[0].role) > 0;
        foreach (NpcSchedule npc in listeners)
        {
            if (npc.followsRules || !npc.TryGetEntry(npc.GetCurrentHour(), out var entry) || song != entry.advanceSong) continue;
            npc.phase = Mathf.Max(npc.phase, entry.minPhase + 1);
            Remember(npc, song);
            advanced = true;
        }
        return advanced;
    }

    private void ShowMessage(string message) => view.ShowCaught(message);

    private void Close()
    {
        if (listeners.Count > 0) Sfx.Play(PlayerSounds.Get.closePerfMenu, transform.position);
        view.Hide();
        IsOpen = false;
        if (failedSong != null)
        {
            foreach (NpcSchedule npc in listeners)
                if (npc != null && npc.TryGetComponent(out InternalState state)) state.NotifySongFailed();
            failedSong = null;
        }
        if (!paused) return;
        paused = false;
        CharacterTime.SetState(TimeState.Running);
    }
}
