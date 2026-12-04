using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

// What the player took from song and journal bubbles. Rewinding and reset cycles keep it; only a hard reset will clear it,
// and then its bubbles show as song and journal bubbles again.
[Serializable]
public class PlayerProgress
{
    public List<JournalEntry> journal = new();
    public List<Song> songs = new();
    public List<Role> songsFrom = new();

    // What a bubble is known by: its journal title, its song's id, or a CanReply line's text.
    public static string KeyOf(ConversationLine line) => line.type switch
    {
        BubbleType.Journal => string.IsNullOrWhiteSpace(line.absorbedJournalTitle) ? line.text : line.absorbedJournalTitle.Trim(),
        BubbleType.Song => line.song != null ? line.song.Id : null,
        _ => line.text,
    };

    public bool Has(BubbleType type, string key) =>
        type == BubbleType.Journal ? journal.Exists(entry => entry.title == key) : songs.Exists(song => song.Id == key);

    public bool Has(ConversationLine line) => Has(line.type, KeyOf(line));

    public void Take(ConversationLine line)
    {
        if (Has(line)) return;
        if (line.type == BubbleType.Journal) journal.Add(new JournalEntry { title = KeyOf(line), from = line.speaker });
        else if (line.song != null) Give(line.song, line.speaker);
    }

    public void Give(Song song, Role from)
    {
        while (songsFrom.Count < songs.Count) songsFrom.Add(Role.Default);
        songs.Add(song);
        songsFrom.Add(from);
    }

    public Role GiverOf(int song) => song < songsFrom.Count ? songsFrom[song] : Role.Default;
}

[Serializable]
public struct JournalEntry
{
    public string title; // shown in the journal: the line's Absorbed Journal Title, else its text
    public Role from;
}

// What the player is in the middle of. Unlike PlayerProgress it goes back with a rewind, so its list is never edited in
// place and a copy of the struct is a snapshot.
[Serializable]
public struct PlayerState : IEquatable<PlayerState>
{
    public List<SeenBubble> seen; // song, journal and CanReply bubbles shown in conversations
    public int coherence;         // wrong songs the song menu still allows
    public float landedAt;        // Rewind.Now of the last fall, -infinity: none this cycle
    [Tooltip("Seconds \"You got caught\" stays up before the cycle resets, keeping songs, journal and the Devil's progress. 0 or less: 4.")]
    public float caughtResetSeconds;

    public PlayerState Saw(SeenBubble bubble)
    {
        if (seen != null && seen.Contains(bubble)) return this;
        PlayerState copy = this;
        copy.seen = seen != null ? new List<SeenBubble>(seen) { bubble } : new List<SeenBubble> { bubble };
        return copy;
    }

    public PlayerState Forget(Predicate<SeenBubble> stale)
    {
        if (seen == null || !seen.Exists(stale)) return this;
        PlayerState copy = this;
        copy.seen = seen.FindAll(bubble => !stale(bubble));
        return copy;
    }

    public bool Equals(PlayerState other) => coherence == other.coherence && landedAt.Equals(other.landedAt)
                                             && (seen ?? new List<SeenBubble>()).SequenceEqual(other.seen ?? new List<SeenBubble>());
    public override bool Equals(object obj) => obj is PlayerState other && Equals(other);
    public override int GetHashCode() => HashCode.Combine(seen?.Count ?? 0, coherence, landedAt);
}

// A bubble shown in the Conversation Interaction of host while it followed routine. Missed until taken or answered.
[Serializable]
public struct SeenBubble : IEquatable<SeenBubble>
{
    public Role host;
    public string routine; // the host's rule then, empty without rules
    public int cycle;
    public BubbleType type;
    public Role speaker;   // for CanReply: the NPC that remembers the answer
    public string key;     // PlayerProgress.KeyOf

    public bool Equals(SeenBubble other) => host == other.host && routine == other.routine && cycle == other.cycle
                                             && type == other.type && speaker == other.speaker && key == other.key;
    public override bool Equals(object obj) => obj is SeenBubble other && Equals(other);
    public override int GetHashCode() => HashCode.Combine(host, routine, cycle, type, speaker, key);
}
