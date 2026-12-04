using UnityEngine;

// swaps the music under everything for another theme, e.g. King Death as the Queen tells the court, through GameMix as the
// intro's theme is, Delay Seconds after it starts. it holds until the day starts again or a rewind goes back to before it,
// then the main theme comes back, unless something else has changed the music since (the credits)
[CreateAssetMenu(menuName = "Scripted Events/Change Song")]
public class ChangeSongEvent : ScriptedEvent
{
    [Tooltip("Plays instead of the main theme. Its Reverse plays while rewinding.")]
    [SerializeField] PlayerSounds.Theme theme;
    [Tooltip("Real seconds after it starts before the music changes, e.g. while a snapshot holds the old one.")]
    [SerializeField] float delaySeconds;

    // the cycle and world clock it started at, to know when it's been undone, and whether it has changed the music yet
    private class Held
    {
        public int cycle;
        public float at;
        public bool playing;
    }

    public override void OnStart(ScriptedEventRun run)
    {
        run.state = new Held { cycle = NpcWorld.Instance.Cycle, at = AdvancingClock.Instance.Seconds };
        Play(run);
    }

    public override EventStatus OnUpdate(ScriptedEventRun run)
    {
        var held = (Held)run.state;
        if (NpcWorld.Instance.Cycle != held.cycle || AdvancingClock.Instance.Seconds < held.at) return EventStatus.Success;
        Play(run);
        return EventStatus.Running;
    }

    public override void OnEnd(ScriptedEventRun run)
    {
        if (((Held)run.state).playing && GameMix.Theme is { } now && now.forward.Guid.Equals(theme.forward.Guid)) GameMix.SetTheme(null);
    }

    private void Play(ScriptedEventRun run)
    {
        var held = (Held)run.state;
        if (held.playing || run.elapsed < delaySeconds) return;
        GameMix.SetTheme(theme);
        held.playing = true;
    }
}
