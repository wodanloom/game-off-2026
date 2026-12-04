using UnityEngine;

public enum EventStatus
{
    Running,
    Success,
    Failure,
}

// a story step done in code, started by a Scripted Event node: OnStart once, OnUpdate each frame until it stops returning
// Running, then OnEnd. it runs in real time, so fast forward, pauses and the song menu don't change its pace.
// the asset is shared by every run (and keeps its fields between plays in the editor), so what a run changes goes on the run
public abstract class ScriptedEvent : ScriptableObject
{
    public virtual void OnStart(ScriptedEventRun run) { }

    public abstract EventStatus OnUpdate(ScriptedEventRun run);

    public virtual void OnEnd(ScriptedEventRun run) { }
}

// one run of an event: who started it, the real seconds since, and how it went
public class ScriptedEventRun
{
    public ScriptedEvent scriptedEvent;
    public Role owner;
    public float elapsed;   // unscaled seconds since OnStart
    public float deltaTime; // unscaled seconds since the last OnUpdate
    public EventStatus status = EventStatus.Running;
    public object state;    // what the event keeps for this run, e.g. a sound it holds
}
