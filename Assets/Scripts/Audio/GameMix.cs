using FMOD.Studio;
using FMODUnity;
using UnityEngine;

// what plays under everything, read from the world's time each frame: the music, the mix snapshots and the time sounds
public class GameMix : MonoBehaviour
{
    private bool frozen;
    private int epoch;
    private bool pauseMenu;
    private EventInstance music, fastForward, pausedMix, fastMix;
    private PlayerSounds.Theme musicTheme;
    private bool musicReversed;
    private bool musicPlayed; // seen playing, so stopped means it ran out, not that it's still starting
    private static PlayerSounds.Theme? s_Theme; // null: the main theme

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        s_Theme = null;
        s_Story = default;
        s_StorySince = null;
    }

    private static EventInstance s_Story;                   // a snapshot a scripted event holds, see HoldStory
    private static (int cycle, float at)? s_StorySince;     // the cycle and world clock it was held at; null: none held

    // a scripted event's snapshot, e.g. the pause lowpass as the Queen screams: held until ReleaseStory, a new day or a rewind
    // to before it, and meanwhile time freezing for Devil lines or the pause menu neither holds nor lets go of the pause snapshot
    public static void HoldStory(EventReference snapshot)
    {
        Hold(ref s_Story, default, false);
        Hold(ref s_Story, snapshot, true);
        s_StorySince = (NpcWorld.Instance != null ? NpcWorld.Instance.Cycle : 0, AdvancingClock.Instance != null ? AdvancingClock.Instance.Seconds : 0f);
    }

    public static void ReleaseStory()
    {
        Hold(ref s_Story, default, false);
        s_StorySince = null;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Create() => DontDestroyOnLoad(new GameObject(nameof(GameMix), typeof(GameMix)));

    // the music under everything from now on, e.g. the intro's; null, or a theme with no event: back to the main theme
    public static void SetTheme(PlayerSounds.Theme? theme) => s_Theme = theme;
    public static PlayerSounds.Theme? Theme => s_Theme;

    void Update()
    {
        PlayerSounds sounds = PlayerSounds.Get;
        bool fast = Time.timeScale > 1f;
        float speed = MusicSpeed();
        RuntimeManager.StudioSystem.setParameterByName("Speed", speed);
        if (StartScreen.Showing) Hold(ref music, default, false); // the start screen is silent
        else PlayTheme(s_Theme is { } theme && !theme.forward.IsNull ? theme : sounds.mainTheme, speed < 0f);
        if (s_StorySince is { } since && (NpcWorld.Instance == null || AdvancingClock.Instance == null || NpcWorld.Instance.Cycle != since.cycle
                                          || AdvancingClock.Instance.Seconds < since.at)) ReleaseStory();
        // the pause menu and Devil lines, unless a scripted event holds a snapshot
        if (s_StorySince == null) Hold(ref pausedMix, sounds.pauseSnapshot, CharacterTime.World == TimeState.Frozen);
        Hold(ref fastMix, sounds.fastForwardSnapshot, fast);
        Pause();
        FastForward(fast);
        PauseMenu(Player.Songs != null && Player.Songs.PauseMenuOpen);
    }

    void OnDestroy()
    {
        ReleaseStory();
        FastForward(false);
        PauseMenu(false);
        Hold(ref music, default, false);
        Hold(ref pausedMix, default, false);
        Hold(ref fastMix, default, false);
    }

    // the themes' pitch rises 12 semitones per 0.5 of Speed, so 1 + log2(rate) / 2 plays them as fast as time goes, up to 4x;
    // negative while rewinding
    private static float MusicSpeed()
    {
        float rewind = Rewind.RewindSpeed;
        float rate = Mathf.Max(1f, rewind > 0f ? rewind : Time.timeScale);
        float speed = Mathf.Min(2f, 1f + Mathf.Log(rate, 2f) / 2f);
        return rewind > 0f ? -speed : speed;
    }

    // the reverse plays while time runs back, from the mirrored spot, so the music turns around where it is; another
    // theme starts from its top as the last one fades out, and so does one that ran off its end
    private void PlayTheme(PlayerSounds.Theme theme, bool reversed)
    {
        reversed &= !theme.reverse.IsNull;
        PLAYBACK_STATE state = PLAYBACK_STATE.STOPPED;
        if (music.isValid()) music.getPlaybackState(out state);
        if (state == PLAYBACK_STATE.PLAYING) musicPlayed = true;
        bool ended = musicPlayed && state == PLAYBACK_STATE.STOPPED; // e.g. let go past its loop: it never comes back by itself
        bool same = music.isValid() && !ended && theme.forward.Guid.Equals(musicTheme.forward.Guid);
        if (same && reversed == musicReversed) return;
        EventReference sound = reversed ? theme.reverse : theme.forward;
        if (sound.IsNull) return;
        EventInstance next = RuntimeManager.CreateInstance(sound);
        if (same)
        {
            // mirrored around the reverse's length both ways: it's the forward's loop backwards, while the forward runs
            // on past its loop (the tail the loop crossfades with), so its own length would land past the loop
            music.getTimelinePosition(out int at);
            RuntimeManager.GetEventDescription(theme.reverse).getLength(out int length);
            next.setTimelinePosition(Mathf.Max(0, length - at));
        }
        if (music.isValid()) Hold(ref music, default, false);
        next.start();
        music = next;
        musicTheme = theme;
        musicReversed = reversed;
        musicPlayed = false;
    }

    // starts it when on, stops it with its fade or release when not; never through Sfx, so a rewind can't replay it
    private static void Hold(ref EventInstance held, EventReference sound, bool on)
    {
        if (on == held.isValid() || on && sound.IsNull) return;
        if (on)
        {
            held = RuntimeManager.CreateInstance(sound);
            held.start();
            return;
        }
        held.stop(FMOD.Studio.STOP_MODE.ALLOWFADEOUT);
        held.release();
        held.clearHandle();
    }

    // the menu's own sounds; the snapshot is held above
    private void PauseMenu(bool open)
    {
        if (open == pauseMenu) return;
        pauseMenu = open;
        EventReference sound = open ? PlayerSounds.Get.pauseGame : PlayerSounds.Get.unpauseGame;
        if (!sound.IsNull) RuntimeManager.PlayOneShot(sound, At);
    }

    // the pause menu and devil lines freeze time; a rewind puts it back without anyone pausing, so it only catches up
    private void Pause()
    {
        if (CharacterTime.World == TimeState.Rewinding) return;
        bool now = CharacterTime.World == TimeState.Frozen;
        bool rewound = epoch != Rewind.Epoch;
        epoch = Rewind.Epoch;
        if (now != frozen && !rewound) Sfx.Play(now ? PlayerSounds.Get.pauseTime : PlayerSounds.Get.unpauseTime, At);
        frozen = now;
    }

    private void FastForward(bool on)
    {
        if (on == fastForward.isValid() || PlayerSounds.Get.fastForward.IsNull) return;
        if (on)
        {
            fastForward = RuntimeManager.CreateInstance(PlayerSounds.Get.fastForward);
            fastForward.start();
            return;
        }
        fastForward.setParameterByNameWithLabel("FastForward", "Off"); // plays the release tail
        fastForward.release();
        fastForward.clearHandle();
    }

    private static Vector3 At => Player.Transform != null ? Player.Transform.position : Vector3.zero;
}
