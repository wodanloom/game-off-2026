using System;
using System.Collections.Generic;
using UnityEngine;

// what a reload keeps, the same as rewinding to the cycle's start: what the reset kept as the cycle began, and what the
// player took and the devil lines already shown as they are now, since rewinds never undo those
[Serializable]
public class SaveData
{
    public const int Version = 1; // bump when older saves no longer fit the graphs
    public int version = Version;
    public int cycle;
    public List<KeptNpc> kept = new();
    public List<WaitState> waits = new(); // the kept NPCs', in graph order
    public List<string> heard = new();    // Conversation.KeyText
    public List<JournalEntry> journal = new();
    public List<string> songs = new();    // Song.Id
    public List<Role> songsFrom = new();
    public List<string> devilHeard = new();

    // nothing taken or heard yet, e.g. right after a hard reset: loading it would only skip the intro
    public bool HasProgress => journal.Count > 0 || songs.Count > 0 || devilHeard.Count > 0;
}

[Serializable]
public struct KeptNpc
{
    public Role role;
    public InternalStateData data;
    public Vector3 position;
}

// saves on its own, and loads on the first frame, once every graph has added its rules: a load is a reset into the next
// cycle. on Main Character; NpcWorld adds it when the scene has none
[DefaultExecutionOrder(100)] // after NpcWorld's LateUpdate, so a new cycle is taken once it's reset
public class SaveGame : MonoBehaviour
{
    [Tooltip("Off: Play in the editor neither loads nor saves, so it's always a new game.")]
    [SerializeField] bool inEditor;
    [Tooltip("Seconds between checks for something new to save.")]
    [SerializeField] float checkSeconds = 2f;

    private const string Key = "game-off-2026.jester/save"; // itch.io serves every game from one origin
    public static bool Continues { get; private set; } // a save is loading, so the intro is skipped

    private SaveData m_Loading; // read in Awake, put in the world on the first frame
    private SaveData m_Save;    // null until loaded
    private string m_Written;
    private int m_Cycle = -1;
    private int m_Taken;
    private float m_NextCheck;

    // before any Start, so the intro knows. a broken save throws here once and it's a new game
    void Awake()
    {
        Continues = false;
        if (Application.isEditor && !inEditor) return;
        string json = SaveStore.Read(Key);
        if (string.IsNullOrEmpty(json)) return;
        SaveData save = JsonUtility.FromJson<SaveData>(json);
        if (save.version == SaveData.Version && save.HasProgress) m_Loading = save;
        Continues = m_Loading != null;
    }

    void LateUpdate()
    {
        if (Application.isEditor && !inEditor) return;
        if (m_Save == null) Load();
        bool newCycle = m_Cycle != NpcWorld.Instance.Cycle; // a reset, a rewind to the start, or the load
        if (newCycle)
        {
            m_Cycle = NpcWorld.Instance.Cycle;
            NpcWorld.Instance.SaveTo(m_Save);
        }
        if (newCycle || Due()) Write();
    }

    void Start() => SaveStore.WhenHidden(gameObject.name, nameof(PageHidden));

    // the tab went to the background or is closing: nothing runs after this until it's back
    void PageHidden() => Write();

    void OnApplicationFocus(bool focused)
    {
        if (!focused) Write();
    }

    void OnApplicationQuit() => Write();

    [ContextMenu("Delete Save")]
    void Delete() => SaveStore.Delete(Key);

    private void Load()
    {
        m_Save = new SaveData();
        if (m_Loading == null) return;
        if (Player.Runner != null) Player.Runner.LoadFrom(m_Loading);
        NpcWorld.Instance.LoadFrom(m_Loading);
        m_Loading = null;
    }

    // safe at any moment: rewinding and listening never change what's saved
    private void Write()
    {
        if (m_Save == null) return; // it would save a new game over the one about to load
        if (Player.Runner != null) Player.Runner.SaveTo(m_Save);
        string json = JsonUtility.ToJson(m_Save);
        if (json == m_Written) return;
        SaveStore.Write(Key, json);
        m_Written = json;
    }

    // a taken song or journal entry at once (a hard reset's clearing too), the devil lines shown every checkSeconds
    private bool Due()
    {
        int taken = Player.Runner != null ? Player.Runner.progress.journal.Count + Player.Runner.progress.songs.Count : 0;
        if (taken == m_Taken && Time.unscaledTime < m_NextCheck) return false;
        m_Taken = taken;
        m_NextCheck = Time.unscaledTime + checkSeconds;
        return true;
    }
}
