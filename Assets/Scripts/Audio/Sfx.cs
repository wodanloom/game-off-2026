using System.Collections.Generic;
using FMODUnity;
using UnityEngine;

// every one-shot goes through here, so a rewind can play it back reversed
public static class Sfx
{
    public static readonly SoundLog Log = new();

    private const string Direction = "Direction";

    // label null: the parameter keeps its initial value from FMOD
    public static void Play(EventReference sound, Vector3 at, string parameter = null, string label = null)
    {
        if (sound.IsNull || CharacterTime.World == TimeState.Rewinding) return;
        var played = new PlayedSound { sound = sound, at = at, parameter = parameter, label = label, time = Rewind.Now };
        if (Start(played, reversed: false)) Log.Add(played);
    }

    // by its path, e.g. event:/SFX/Characters/Female/Queen No, as a Play Sound node gives it
    public static void Play(string path, Vector3 at)
    {
        EventReference sound = RuntimeManager.PathToEventReference(path);
        if (sound.IsNull) Debug.LogWarning($"[FMOD] No event {path}");
        else Play(sound, at);
    }

    public static void PlayAny(EventReference[] sounds, Vector3 at)
    {
        if (sounds != null && sounds.Length > 0) Play(sounds[Random.Range(0, sounds.Length)], at);
    }

    // only events with a Direction parameter (Forward/Reverse) have reversed instruments
    public static void PlayReversed(PlayedSound played) => Start(played, reversed: true);

    private static bool Start(PlayedSound played, bool reversed)
    {
        bool found = RuntimeManager.StudioSystem.getEventByID(played.sound.Guid, out var description) == FMOD.RESULT.OK;
        if (!found) Debug.LogWarning($"[FMOD] Event not found: {played.sound}");
        if (!found || reversed && description.getParameterDescriptionByName(Direction, out _) != FMOD.RESULT.OK) return false;
        description.createInstance(out var instance);
        instance.set3DAttributes(played.at.To3DAttributes());
        if (played.label != null) instance.setParameterByNameWithLabel(played.parameter, played.label);
        if (reversed) instance.setParameterByNameWithLabel(Direction, "Reverse");
        instance.start();
        instance.release();
        return true;
    }
}

public struct PlayedSound
{
    public EventReference sound;
    public Vector3 at;
    public string parameter, label;
    public float time; // Rewind.Now
}

public class SoundLog : IRewindable
{
    private readonly List<PlayedSound> m_Played = new();

    public void Add(PlayedSound played) => m_Played.Add(played);

    public void Record(float time) { } // filled by Sfx.Play

    public void Restore(float time)
    {
        // TODO
    }

    public void Cut(float time) => m_Played.RemoveAll(played => played.time > time);
}
