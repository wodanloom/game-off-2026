using UnityEngine;

// lets go of the snapshot a Hold Snapshot event holds until released, and time freezing holds the pause snapshot again
[CreateAssetMenu(menuName = "Scripted Events/Release Snapshot")]
public class ReleaseSnapshotEvent : ScriptedEvent
{
    public override void OnStart(ScriptedEventRun run) => GameMix.ReleaseStory();

    public override EventStatus OnUpdate(ScriptedEventRun run) => EventStatus.Success;
}
