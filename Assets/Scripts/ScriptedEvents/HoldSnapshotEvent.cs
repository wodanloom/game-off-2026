using FMOD.Studio;
using FMODUnity;
using UnityEngine;

// holds a mix snapshot, e.g. the pause menu's lowpass on the music as the Queen screams. timed, its own instance, so the
// pause menu holding the same one at the time doesn't cut it short; until released, GameMix holds it (see HoldStory)
[CreateAssetMenu(menuName = "Scripted Events/Hold Snapshot")]
public class HoldSnapshotEvent : ScriptedEvent
{
    [Tooltip("Empty: the Pause Snapshot, the one the pause menu holds.")]
    [SerializeField] EventReference snapshot;
    [Tooltip("Real seconds it's held, then it lets go as the snapshot fades out. Left out when held until released.")]
    [SerializeField] float seconds = 4f;
    [Tooltip("On: held until a Release Snapshot event, a new day or a rewind to before it. Meanwhile time freezing for Devil lines or the pause menu neither holds nor lets go of the pause snapshot.")]
    [SerializeField] bool untilReleased;

    private EventReference Held => snapshot.IsNull ? PlayerSounds.Get.pauseSnapshot : snapshot;

    public override void OnStart(ScriptedEventRun run)
    {
        if (untilReleased) { GameMix.HoldStory(Held); return; }
        if (Held.IsNull) return;
        EventInstance instance = RuntimeManager.CreateInstance(Held);
        instance.start();
        run.state = instance;
    }

    public override EventStatus OnUpdate(ScriptedEventRun run) =>
        untilReleased || run.elapsed >= seconds ? EventStatus.Success : EventStatus.Running;

    public override void OnEnd(ScriptedEventRun run)
    {
        if (!(run.state is EventInstance instance)) return;
        instance.stop(STOP_MODE.ALLOWFADEOUT);
        instance.release();
    }
}
