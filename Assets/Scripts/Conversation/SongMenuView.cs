using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Febucci.TextAnimatorForUnity.TextMeshPro;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

public class SongMenuView : MonoBehaviour
{
    public struct Entry
    {
        public string text;
        public string from;
        public UnityEngine.Sprite icon;
    }

    public struct SongOption
    {
        public string title;
        public string from;
        public UnityEngine.Sprite icon;
        public string reason;
        public bool pickable;
    }

    public class CardPointer : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerClickHandler
    {
        public Action entered;
        public Action exited;
        public Action clicked;
        public void OnPointerEnter(PointerEventData eventData) => entered?.Invoke();
        public void OnPointerExit(PointerEventData eventData) => exited?.Invoke();
        public void OnPointerClick(PointerEventData eventData) => clicked?.Invoke();
    }

    private sealed class Card
    {
        public RectTransform rect;
        public Vector2 home;
        public float slide;
        public float delay;
        public float bob;
        public Image outline;
        public Image glow; // the outer frame, lit while focused
        public Color accent;
        public RectTransform[] sparkles;
        public bool still; // bobs and pulses only while hovered
        public bool hovered;
    }

    private const float Width = 1920f;
    private const float Height = 1080f;
    private const float ColumnWidth = 700f;
    private const float ColumnX = 480f;
    private const float Gap = 18f;
    private const float TextureDim = 0.45f;
    private static readonly Vector2 TextureBleed = new(24f, 12f);
    private const float Headroom = 30f;
    private const float Icon = 76f;
    private static readonly Vector2 Padding = new(26f, 20f);
    private static readonly Color TextColor = new(0.96f, 0.94f, 1f);
    private const string ResetText = "Reset Progress";
    private static readonly Vector2 ResetSize = new((ColumnWidth - 20f) / 4f, 38f); // a quarter of a song card's width, half a one-line one's height
    private static readonly Vector2 ResetCorner = new(-24f, 24f);
    private const float GlowSpread = 4f;
    private const float Stagger = 0.04f; // between cards entering, counted in each column
    private const int MaxStagger = 8;    // later cards enter with the eighth, so a long journal doesn't hold the rest back
    private static readonly Regex Animated = new(@"</?(wave|shake)\b[^>]*>"); // Text Animator's tags; TMP's own need no animator

    private SpeechBubble style;
    private RectTransform root;
    private Image backdrop;
    private readonly List<Card> cards = new();
    private readonly List<Card> songs = new();
    private readonly List<int> songIndex = new();
    private ScrollRect songScroll;
    private Action<int> choose;
    private Action reset;
    private string shown; // what the menu holds, so opening it again unchanged only replays its entrance
    private int selected = -1;
    private float openedAt;

    public static SongMenuView Create(SpeechBubble style)
    {
        var host = new GameObject("Song Menu", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        var canvas = host.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 100;
        var scaler = host.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(Width, Height);
        scaler.matchWidthOrHeight = 0.5f;

        var view = host.AddComponent<SongMenuView>();
        view.style = style;
        view.root = (RectTransform)host.transform;
        view.backdrop = NewImage("Backdrop", view.root, null, new Color(0.04f, 0.02f, 0.07f, 0.85f));
        Stretch(view.backdrop.rectTransform);
        host.SetActive(false);
        return view;
    }

    public void Show(string devilLine, IReadOnlyList<Entry> journal, IReadOnlyList<SongOption> options, Action<int> onChoose, Action onReset = null)
    {
        gameObject.SetActive(true);
        choose = onChoose;
        reset = onReset;
        string content = Content(devilLine, journal, options, onReset != null);
        if (content == shown)
        {
            Replay();
            return;
        }
        Clear();
        shown = content;
        float top = Height * 0.5f - 50f;

        if (!string.IsNullOrWhiteSpace(devilLine))
        {
            Color devil = Color.Lerp(style.DevilColor, Color.white, 0.25f);
            top -= AddCard(root, devilLine, null, 30f, 1100f, new Vector2(0f, top), 0f, 0f,
                new Color(0.2f, 0.04f, 0.28f, 0.96f), devil, false) + 30f;
        }

        Title("Journal", new Vector2(-ColumnX, top - 30f));
        Title("Songs", new Vector2(ColumnX, top - 30f));
        top -= 80f;
        float bottom = -Height * 0.5f + 50f;

        RectTransform journalContent = Column(new Vector2(-ColumnX, top), top - bottom, out _);
        float y = Headroom;
        UnityEngine.Sprite paper = style.ArtOf(BubbleType.Journal).pattern;
        var speakers = new List<string>();
        foreach (Entry entry in journal)
            if (!speakers.Contains(entry.from ?? "")) speakers.Add(entry.from ?? "");
        if (speakers.Remove("")) speakers.Add("");
        foreach (string speaker in speakers)
        {
            List<Entry> notes = new List<Entry>(journal).FindAll(entry => (entry.from ?? "") == speaker);
            if (speaker != "")
                y += AddCard(journalContent, $"<b>{speaker}</b>", notes[0].icon, 30f, ColumnWidth - 20f, new Vector2(0f, -y), -70f, 0f,
                    new Color(0.12f, 0.16f, 0.32f, 0.98f), style.JournalColor, false, paper) + Gap * 0.5f;
            foreach (Entry note in notes)
                y += AddCard(journalContent, note.text, null, 24f, ColumnWidth - 70f, new Vector2(speaker != "" ? 25f : 0f, -y), -70f, 3f,
                    new Color(0.08f, 0.11f, 0.22f, 0.95f), style.JournalColor, false, paper) + Gap * 0.6f;
            y += Gap;
        }
        journalContent.sizeDelta = new Vector2(0f, y + 20f);

        RectTransform songContent = Column(new Vector2(ColumnX, top), top - bottom, out songScroll);
        y = Headroom;
        UnityEngine.Sprite sheet = style.ArtOf(BubbleType.Song).pattern;
        for (int i = 0; i < options.Count; i++) y += AddSong(songContent, options[i], i, y, sheet) + Gap;
        songContent.sizeDelta = new Vector2(0f, y + 20f);
        if (onReset != null) AddReset();

        selected = -1; // nothing lit until hovered or picked with the keys
        openedAt = Time.unscaledTime;
    }

    private float AddSong(RectTransform parent, SongOption option, int index, float y, UnityEngine.Sprite sheet)
    {
        bool shiny = string.IsNullOrEmpty(option.reason);
        string text = shiny ? $"<wave>{option.title}</wave>" : option.title;
        if (!string.IsNullOrEmpty(option.from)) text += $"\n<size=70%>from <b>{option.from}</b></size>";
        if (!shiny) text += $"\n<size=70%><i>{option.reason}</i></size>";
        Color fill = shiny ? new Color(0.2f, 0.08f, 0.26f, 0.96f) : new Color(0.13f, 0.13f, 0.15f, 0.9f);
        Color accent = shiny ? style.ShinyColor : new Color(0.5f, 0.5f, 0.55f);
        float height = AddCard(parent, text, option.icon, 28f, ColumnWidth - 20f, new Vector2(0f, -y), 70f, shiny ? 5f : 0f,
            fill, accent, shiny, shiny ? sheet : null);
        if (!shiny || !option.pickable) return height; // the pause menu: only looked at, so nothing hovers

        Card card = cards[cards.Count - 1];
        var pointer = card.rect.gameObject.AddComponent<CardPointer>();
        pointer.entered = () => card.hovered = true;
        pointer.exited = () => card.hovered = false;
        songs.Add(card);
        songIndex.Add(index);
        int position = songs.Count - 1;
        pointer.entered += () => selected = position;
        pointer.exited += () => { if (selected == position) selected = -1; };
        pointer.clicked = () => choose?.Invoke(index);
        return height;
    }

    // the same menu as last time: back to the top, nothing hovered, entering again
    private void Replay()
    {
        foreach (ScrollRect scroll in root.GetComponentsInChildren<ScrollRect>()) scroll.content.anchoredPosition = Vector2.zero;
        foreach (Card card in cards) card.hovered = false;
        selected = -1;
        openedAt = Time.unscaledTime;
    }

    private static string Content(string devilLine, IReadOnlyList<Entry> journal, IReadOnlyList<SongOption> options, bool resets)
    {
        var key = new System.Text.StringBuilder(devilLine).Append('\n').Append(resets);
        foreach (Entry entry in journal) key.Append('\n').Append(entry.from).Append('\t').Append(entry.text);
        foreach (SongOption option in options) key.Append('\n').Append(option.from).Append('\t').Append(option.title).Append('\t').Append(option.reason).Append(option.pickable);
        return key.ToString();
    }

    public void ShowCaught(string message)
    {
        gameObject.SetActive(true);
        Clear();
        shown = null;
        choose = null;
        AddCard(root, $"<shake>{message}</shake>", null, 60f, 900f, new Vector2(0f, 110f), 0f, 0f,
            new Color(0.3f, 0.03f, 0.05f, 0.97f), new Color(1f, 0.2f, 0.2f), false);
        openedAt = Time.unscaledTime;
    }

    public void Hide() => gameObject.SetActive(false);

    void Update()
    {
        float now = Time.unscaledTime;
        float since = now - openedAt;
        backdrop.color = new Color(backdrop.color.r, backdrop.color.g, backdrop.color.b, 0.85f * Mathf.Clamp01(since / 0.2f));

        HandleKeys();

        for (int i = 0; i < cards.Count; i++)
        {
            Card card = cards[i];
            float enter = Mathf.Clamp01((since - card.delay) / 0.35f);
            bool focused = card.hovered || selected >= 0 && selected < songs.Count && songs[selected] == card;
            bool moving = focused || !card.still;
            float slide = (1f - Mathf.SmoothStep(0f, 1f, enter)) * card.slide;
            card.rect.anchoredPosition = card.home + new Vector2(slide, moving ? card.bob * Mathf.Sin(now * 2.2f + i * 0.9f) : 0f);
            card.rect.localScale = Vector3.one * EaseOutBack(enter) * (focused ? 1.05f : 1f);

            float glow = focused ? 1f : moving ? 0.55f + 0.25f * Mathf.Sin(now * 2.5f + i) : 0.55f;
            Color frame = focused ? Color.Lerp(card.accent, Color.white, 0.35f) : card.accent;
            card.outline.color = new Color(frame.r, frame.g, frame.b, glow);
            card.glow.color = new Color(card.accent.r, card.accent.g, card.accent.b, focused ? 0.5f + 0.25f * Mathf.Sin(now * 5f) : 0f);
            if (card.sparkles == null) continue;
            for (int s = 0; s < card.sparkles.Length; s++)
            {
                RectTransform sparkle = card.sparkles[s];
                sparkle.localScale = focused ? Vector3.one * Mathf.Abs(Mathf.Sin(now * 3f + s * 1.7f + i)) * 1.3f : Vector3.zero;
                sparkle.localRotation = Quaternion.Euler(0f, 0f, 45f + now * 90f);
            }
        }
    }

    private void HandleKeys()
    {
        Keyboard keys = Keyboard.current;
        if (keys == null || songs.Count == 0) return;
        int before = selected;
        if (keys.downArrowKey.wasPressedThisFrame || keys.sKey.wasPressedThisFrame) selected = (selected + 1) % songs.Count;
        if (keys.upArrowKey.wasPressedThisFrame || keys.wKey.wasPressedThisFrame) selected = (Mathf.Max(selected, 0) - 1 + songs.Count) % songs.Count;
        bool enter = keys.enterKey.wasPressedThisFrame || keys.numpadEnterKey.wasPressedThisFrame;
        if (enter && selected < 0) selected = 0; // nothing lit yet: enter lights the first song, the next enter sings it
        else if (enter) choose?.Invoke(songIndex[selected]);
        if (selected != before && selected >= 0 && selected < songs.Count) KeepVisible(songs[selected]);
    }

    private void KeepVisible(Card card)
    {
        RectTransform content = songScroll.content;
        float view = songScroll.viewport.rect.height;
        float cardTop = -card.home.y;
        float cardBottom = cardTop + card.rect.sizeDelta.y;
        float scroll = content.anchoredPosition.y;
        if (cardTop - Headroom < scroll) scroll = cardTop - Headroom;
        else if (cardBottom > scroll + view) scroll = cardBottom - view;
        content.anchoredPosition = new Vector2(content.anchoredPosition.x, Mathf.Clamp(scroll, 0f, Mathf.Max(0f, content.sizeDelta.y - view)));
    }

    private void Clear()
    {
        for (int i = root.childCount - 1; i >= 0; i--)
        {
            Transform child = root.GetChild(i);
            if (child == backdrop.transform) continue;
            child.SetParent(null, false); // gone now, not at the frame's end, so new cards count their place from the start
            Destroy(child.gameObject);
        }
        cards.Clear();
        songs.Clear();
        songIndex.Clear();
        selected = -1;
    }

    private RectTransform Column(Vector2 topCenter, float height, out ScrollRect scroll)
    {
        Image viewportImage = NewImage("Column", root, null, Color.clear);
        RectTransform viewport = viewportImage.rectTransform;
        viewport.pivot = new Vector2(0.5f, 1f);
        viewport.anchoredPosition = topCenter;
        viewport.sizeDelta = new Vector2(ColumnWidth, height);
        viewport.gameObject.AddComponent<RectMask2D>().padding = new Vector4(-90f, 0f, -90f, 0f);

        RectTransform content = NewChild("Content", viewport);
        content.anchorMin = new Vector2(0f, 1f);
        content.anchorMax = new Vector2(1f, 1f);
        content.pivot = new Vector2(0.5f, 1f);
        content.anchoredPosition = Vector2.zero;

        scroll = viewport.gameObject.AddComponent<ScrollRect>();
        scroll.viewport = viewport;
        scroll.content = content;
        scroll.horizontal = false;
        scroll.movementType = ScrollRect.MovementType.Clamped;
        scroll.scrollSensitivity = 40f;
        return content;
    }

    private float AddCard(RectTransform parent, string text, UnityEngine.Sprite icon, float fontSize, float width, Vector2 topCenter,
        float slide, float bob, Color fill, Color accent, bool shiny, UnityEngine.Sprite texture = null)
    {
        Image panel = NewImage("Card", parent, ProceduralSprites.Panel, fill);
        panel.type = Image.Type.Sliced;
        RectTransform rect = panel.rectTransform;
        rect.anchorMin = rect.anchorMax = parent == root ? new Vector2(0.5f, 0.5f) : new Vector2(0.5f, 1f);
        rect.pivot = new Vector2(0.5f, 1f);

        if (texture != null)
        {
            Image shape = NewImage("Shape", rect, ProceduralSprites.Panel, Color.white);
            shape.type = Image.Type.Sliced;
            Stretch(shape.rectTransform);
            shape.gameObject.AddComponent<Mask>().showMaskGraphic = false;
            RectTransform art = NewImage("Texture", shape.rectTransform, texture, new Color(TextureDim, TextureDim, TextureDim)).rectTransform;
            Stretch(art);
            art.offsetMin = -TextureBleed;
            art.offsetMax = TextureBleed;
        }

        bool hasIcon = icon != null;
        float textLeft = Padding.x + (hasIcon ? Icon + 16f : 0f);
        float textWidth = width - textLeft - Padding.x;

        TextMeshProUGUI label = NewText("Label", rect, fontSize, hasIcon ? TextAlignmentOptions.Left : TextAlignmentOptions.Center);
        float textHeight = label.GetPreferredValues(Animated.Replace(text, ""), textWidth, 0f).y; // measured with its sizes and italics
        float height = Mathf.Max(textHeight, hasIcon ? Icon : 0f) + Padding.y * 2f;
        rect.sizeDelta = new Vector2(width, height);
        Place(label.rectTransform, textLeft, Padding.y, textWidth, height - Padding.y * 2f);
        // an animator per card is costly and shows nothing on its first frame, so plain cards get TMP alone
        if (Animated.IsMatch(text)) label.gameObject.AddComponent<TextAnimator_TMP>().SetText(text);
        else label.text = text;

        if (hasIcon)
        {
            Image frame = NewImage("Portrait", rect, ProceduralSprites.Panel, new Color(1f, 1f, 1f, 0.08f));
            frame.type = Image.Type.Sliced;
            Place(frame.rectTransform, Padding.x, (height - Icon) * 0.5f, Icon, Icon);
            Image portrait = NewImage("Icon", frame.rectTransform, icon, Color.white);
            portrait.preserveAspect = true;
            Stretch(portrait.rectTransform);
            portrait.rectTransform.offsetMin = Vector2.one * 6f;
            portrait.rectTransform.offsetMax = -Vector2.one * 6f;
        }

        Image outline = NewImage("Outline", rect, ProceduralSprites.Outline, accent);
        outline.type = Image.Type.Sliced;
        Stretch(outline.rectTransform);
        Image glow = NewImage("Glow", rect, ProceduralSprites.Outline, Color.clear);
        glow.type = Image.Type.Sliced;
        glow.pixelsPerUnitMultiplier = 0.5f; // twice as thick as the outline
        Stretch(glow.rectTransform);
        glow.rectTransform.offsetMin = -Vector2.one * GlowSpread;
        glow.rectTransform.offsetMax = Vector2.one * GlowSpread;

        cards.Add(new Card
        {
            rect = rect, home = topCenter, slide = slide, delay = Mathf.Min(rect.GetSiblingIndex(), MaxStagger) * Stagger, bob = bob,
            outline = outline, glow = glow, accent = accent, sparkles = shiny ? AddSparkles(rect) : null,
        });
        return height;
    }

    // a small song card on the devil's bubble in the bottom right corner, mouse only so a stray Enter can't reach it
    private void AddReset()
    {
        AddCard(root, ResetText, null, 28f, ResetSize.x, Vector2.zero, 0f, 3f,
            new Color(0.2f, 0.04f, 0.28f, 0.96f), style.ShinyColor, true, style.ArtOf(BubbleType.Devil).box);
        Card card = cards[cards.Count - 1];
        card.still = true;
        card.home = ResetCorner;
        card.rect.anchorMin = card.rect.anchorMax = card.rect.pivot = new Vector2(1f, 0f);
        card.rect.sizeDelta = ResetSize;

        var label = card.rect.GetComponentInChildren<TextMeshProUGUI>();
        Stretch(label.rectTransform);
        label.rectTransform.offsetMin = new Vector2(10f, 4f);
        label.rectTransform.offsetMax = new Vector2(-10f, -4f);
        label.textWrappingMode = TextWrappingModes.NoWrap;
        label.enableAutoSizing = true;
        label.fontSizeMin = 12f;
        label.fontSizeMax = 28f;
        var text = label.gameObject.AddComponent<TextAnimator_TMP>(); // waves while hovered
        text.SetText(ResetText);
        var pointer = card.rect.gameObject.AddComponent<CardPointer>();
        pointer.entered = () => { card.hovered = true; text.SetText($"<wave>{ResetText}</wave>"); };
        pointer.exited = () => { card.hovered = false; text.SetText(ResetText); };
        pointer.clicked = () => reset?.Invoke();
    }

    private RectTransform[] AddSparkles(RectTransform card)
    {
        const int count = 5;
        var sparkles = new RectTransform[count];
        for (int i = 0; i < count; i++)
        {
            Image sparkle = NewImage("Sparkle", card, ProceduralSprites.Square, style.SparkleColor);
            RectTransform rect = sparkle.rectTransform;
            rect.anchorMin = rect.anchorMax = new Vector2((i + 0.5f) / count, i % 2 == 0 ? 1f : 0f);
            rect.sizeDelta = Vector2.one * 12f;
            rect.anchoredPosition = Vector2.zero;
            sparkles[i] = rect;
        }
        return sparkles;
    }

    private void Title(string text, Vector2 center)
    {
        TextMeshProUGUI title = NewText(text, root, 44f, TextAlignmentOptions.Center);
        title.rectTransform.anchoredPosition = center;
        title.rectTransform.sizeDelta = new Vector2(ColumnWidth, 64f);
        title.fontStyle = FontStyles.Bold | FontStyles.SmallCaps;
        title.text = text;
    }

    private TextMeshProUGUI NewText(string name, Transform parent, float size, TextAlignmentOptions alignment)
    {
        var text = NewChild(name, parent).gameObject.AddComponent<TextMeshProUGUI>();
        text.font = style.Font;
        text.fontSize = size;
        text.color = TextColor;
        text.alignment = alignment;
        text.textWrappingMode = TextWrappingModes.Normal;
        text.raycastTarget = false;
        return text;
    }

    private static Image NewImage(string name, Transform parent, UnityEngine.Sprite sprite, Color color)
    {
        var image = NewChild(name, parent).gameObject.AddComponent<Image>();
        image.sprite = sprite;
        image.color = color;
        image.raycastTarget = name is "Card" or "Column" or "Backdrop";
        return image;
    }

    private static RectTransform NewChild(string name, Transform parent)
    {
        var child = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
        child.SetParent(parent, false);
        return child;
    }

    private static void Place(RectTransform rect, float left, float top, float width, float height)
    {
        rect.anchorMin = rect.anchorMax = new Vector2(0f, 1f);
        rect.pivot = new Vector2(0f, 1f);
        rect.anchoredPosition = new Vector2(left, -top);
        rect.sizeDelta = new Vector2(width, height);
    }

    private static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
    }

    private static float EaseOutBack(float x)
    {
        const float overshoot = 1.70158f;
        float t = x - 1f;
        return 1f + (overshoot + 1f) * t * t * t + overshoot * t * t;
    }
}
