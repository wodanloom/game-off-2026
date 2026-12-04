using Febucci.TextAnimatorForUnity;
using FMODUnity;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

public class SongLyrics : MonoBehaviour
{
    [SerializeField] TMP_Text label;
    [SerializeField] TypewriterComponent typewriter;
    [SerializeField] CanvasGroup group;
    [SerializeField] EventReference jingle;
    [Tooltip("The shortest the whole performance lasts. Long lyrics take as long as they need to type.")]
    [SerializeField] float seconds = 5f;
    [Tooltip("Once the last line is typed, the poem stays at least this long.")]
    [SerializeField] float holdSeconds = 1f;
    [SerializeField] float fadeSeconds = 0.6f;
    [SerializeField] float rushSpeed = 40f;
    [SerializeField, Range(0.4f, 2f)] float titleSize = 0.7f;
    [SerializeField] Color titleColor = new(1f, 0.85f, 0.45f);
    [Header("Sparkles")]
    [Tooltip("Empty: a plain diamond.")]
    [SerializeField] UnityEngine.Sprite sparkleSprite;
    [Tooltip("Empty: UI/Default, hidden behind walls like the scene.")]
    [SerializeField] Material sparkleMaterial;
    [SerializeField] Color sparkleColor = new(1f, 0.97f, 0.75f);
    [SerializeField] int sparkleCount = 10;
    [SerializeField] float sparkleSize = 26f;
    [Tooltip("How far out from the poem they twinkle.")]
    [SerializeField] float sparklePadding = 40f;
    [Header("Crawl")]
    [SerializeField] RectTransform crawl;
    [SerializeField] float crawlSpeed = 60f;

    private RectTransform[] sparkles;
    private float startedAt;
    private float typedAt;
    private float endedAt;
    private float hold;
    private float extra;
    private int rushTo;

    public bool Playing => gameObject.activeSelf;

    void Awake()
    {
        typewriter.onTextShowed.AddListener(() => typedAt = Time.unscaledTime);
        sparkles = new RectTransform[sparkleCount];
        for (int i = 0; i < sparkleCount; i++) sparkles[i] = NewSparkle();
    }

    // the poem grows up from bottom
    public void Play(Song song, Vector3 bottom)
    {
        transform.position = bottom;
        Play(song);
    }

    public void Play(Song song) => Play(song, holdSeconds);

    // hold: how long the whole poem stays once typed, unless Advance ends it sooner
    public void Play(Song song, float hold)
    {
        this.hold = hold;
        // for now: King is People and Privileged Monarch play longer
        extra = song.Id switch { "Story_OnYourSide" => 3f, "Story_NeverLived" => 2.5f, _ => 0f };
        group.alpha = 1f;
        startedAt = Time.unscaledTime;
        typedAt = endedAt = -1f;
        rushTo = -1;
        gameObject.SetActive(true);
        typewriter.ShowText(Poem(song));
        Sfx.Play(jingle, transform.position);
    }

    void Update()
    {
        Twinkle();
        if (crawl != null)
        {
            Crawl();
            return;
        }
        if (Time.unscaledTime > startedAt && AdvancePressed()) Advance();
        if (rushTo >= 0 && Typed() > rushTo)
        {
            rushTo = -1;
            typewriter.SetTypewriterSpeed(1f);
        }
        if (typedAt < 0f) return;
        float fadeFrom = endedAt >= 0f ? endedAt : Mathf.Max(typedAt + hold, startedAt + seconds - fadeSeconds) + extra;
        float fade = Mathf.Clamp01((Time.unscaledTime - fadeFrom) / fadeSeconds);
        group.alpha = 1f - fade;
        if (fade >= 1f) gameObject.SetActive(false);
    }

    private void Advance()
    {
        if (typedAt >= 0f)
        {
            if (endedAt < 0f) endedAt = Time.unscaledTime;
            return;
        }
        TMP_TextInfo info = label.textInfo;
        if (info.characterCount == 0) return;
        int line = info.characterInfo[Mathf.Min(Typed(), info.characterCount - 1)].lineNumber;
        rushTo = info.lineInfo[line].lastCharacterIndex;
        typewriter.SetTypewriterSpeed(rushSpeed);
    }

    private int Typed()
    {
        TMP_TextInfo info = label.textInfo;
        var characters = typewriter.TextAnimator.Characters;
        int count = Mathf.Min(info.characterCount, characters.Length);
        for (int i = 0; i < count; i++)
            if (info.characterInfo[i].isVisible && !characters[i].isVisible) return i;
        return count;
    }

    private static bool AdvancePressed()
    {
        PlayerInput input = Player.Runner != null ? Player.Runner.GetComponent<PlayerInput>() : null;
        InputAction action = input != null && input.actions != null ? input.actions.FindAction("Advance") : null;
        if (action != null) return action.WasPressedThisFrame();
        return Keyboard.current != null && Keyboard.current.spaceKey.wasPressedThisFrame;
    }

    private void Crawl()
    {
        float risen = (Time.unscaledTime - startedAt) * crawlSpeed;
        label.rectTransform.anchoredPosition = Vector2.up * (risen - crawl.rect.height);
        if (risen > crawl.rect.height + label.preferredHeight) gameObject.SetActive(false);
    }

    private string Poem(Song song)
    {
        string title = $"<size={titleSize * 100f:0}%><color=#{ColorUtility.ToHtmlStringRGB(titleColor)}><smallcaps>{song.Title}</smallcaps></color></size>";
        string verses = string.IsNullOrWhiteSpace(song.Lyrics) ? "" : song.Lyrics.Trim();
        return verses.Length == 0 ? title : $"{title}\n\n{verses}";
    }

    // Around the poem, twinkling like the sparkles of a CanReply bubble.
    private void Twinkle()
    {
        Bounds poem = crawl != null ? new Bounds(crawl.rect.center, crawl.rect.size) : label.textBounds;
        Vector2 reach = (Vector2)poem.extents + Vector2.one * sparklePadding;
        float t = Time.unscaledTime;
        for (int i = 0; i < sparkles.Length; i++)
        {
            float angle = i * Mathf.PI * 2f / sparkles.Length;
            RectTransform sparkle = sparkles[i];
            sparkle.localPosition = poem.center + new Vector3(Mathf.Cos(angle) * reach.x, Mathf.Sin(angle) * reach.y, 0f);
            sparkle.localScale = Vector3.one * Mathf.Abs(Mathf.Sin(t * 3f + i * 1.7f));
            sparkle.localRotation = Quaternion.Euler(0f, 0f, 45f + t * 90f);
        }
    }

    private RectTransform NewSparkle()
    {
        var sparkle = new GameObject("Sparkle", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
        sparkle.transform.SetParent(crawl != null ? crawl : label.transform, false);
        sparkle.gameObject.layer = gameObject.layer;
        sparkle.sprite = sparkleSprite;
        sparkle.material = sparkleMaterial;
        sparkle.color = sparkleColor;
        sparkle.raycastTarget = false;
        sparkle.maskable = false;
        sparkle.rectTransform.sizeDelta = Vector2.one * sparkleSize;
        return sparkle.rectTransform;
    }
}
