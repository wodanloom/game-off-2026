using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class ScreenFade : MonoBehaviour
{
    private const float SavedHoldSeconds = 1.5f;
    private const float SavedFadeSeconds = 0.4f;
    private const int WheelDots = 8;
    private const float WheelRadius = 10f;
    private const float WheelDotSize = 4f;
    private const float WheelStepsPerSecond = 10f;
    private const float ChapterWaitSeconds = 0.6f;
    private const float ChapterSeconds = 5.5f;
    private const float ChapterFadeSeconds = 1.2f;
    private const float ChapterOutline = 0.2f;
    private const float ChapterSize = 30f;
    private const float ChapterNameSize = 84f;
    private const float ChapterBarWidth = 150f;
    private const float ChapterBarGem = 12f;

    private static ScreenFade instance;

    private CanvasGroup group;
    private float target;
    private float seconds;
    private float wait;
    private CanvasGroup saved;
    private Transform wheel;
    private bool saving;
    private float savedLeft;
    private CanvasGroup chapter;
    private TMP_Text chapterTitle;
    private TMP_Text chapterName;
    private float chapterLeft;

    public static float Alpha => instance != null ? instance.group.alpha : 0f;

    public static void To(float alpha, float seconds = 0f, float wait = 0f, bool saving = false)
    {
        if (instance == null) instance = ScreenFade.Create();
        if (alpha > 0f) instance.saving = saving;
        else if ((saving || instance.saving) && seconds > 0f && instance.group.alpha >= 1f) instance.savedLeft = wait + seconds + SavedHoldSeconds;
        instance.target = alpha;
        instance.seconds = seconds;
        instance.wait = wait;
        if (seconds <= 0f) instance.group.alpha = alpha;
    }

    public static void ShowChapter(string title, string name)
    {
        if (instance == null) instance = ScreenFade.Create();
        instance.chapterTitle.text = title;
        instance.chapterName.text = name;
        foreach (TMP_Text text in new[] { instance.chapterTitle, instance.chapterName })
        {
            if (Player.Runner != null) text.font = Player.Runner.BubblePrefab.Font;
            text.outlineColor = Color.black;
            text.outlineWidth = ChapterOutline;
        }
        instance.chapterLeft = ChapterSeconds + ChapterWaitSeconds;
    }

    void Update()
    {
        float delta = Mathf.Min(Time.unscaledDeltaTime, 0.05f);
        wait -= delta;
        if (seconds > 0f && wait <= 0f) group.alpha = Mathf.MoveTowards(group.alpha, target, delta / seconds);
        savedLeft -= delta;
        saved.alpha = Mathf.MoveTowards(saved.alpha, savedLeft > 0f ? 1f : 0f, delta / SavedFadeSeconds);
        wheel.localEulerAngles = Vector3.back * (360f / WheelDots * (int)(Time.unscaledTime * WheelStepsPerSecond));
        bool playing = group.alpha <= 0f && CharacterTime.World == TimeState.Running;
        if (playing) chapterLeft -= delta;
        chapter.alpha = Mathf.Clamp01(Mathf.Min(chapterLeft, ChapterSeconds - chapterLeft) / ChapterFadeSeconds);
    }

    private static ScreenFade Create()
    {
        var host = new GameObject("Screen Fade", typeof(Canvas), typeof(CanvasScaler), typeof(ScreenFade));
        var canvas = host.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 200;
        var scaler = host.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;
        var fade = host.GetComponent<ScreenFade>();

        Image black = NewImage("Black", host.transform, Color.black);
        black.rectTransform.anchorMin = Vector2.zero;
        black.rectTransform.anchorMax = Vector2.one;
        black.rectTransform.offsetMin = black.rectTransform.offsetMax = Vector2.zero;
        fade.group = NewGroup(black);

        TMP_Text saved = NewText("Progress Saved", host.transform, 28f, TextAlignmentOptions.Right);
        saved.text = "Progress saved";
        saved.rectTransform.anchorMin = saved.rectTransform.anchorMax = saved.rectTransform.pivot = new Vector2(1f, 0f);
        saved.rectTransform.anchoredPosition = new Vector2(-88f, 32f);
        saved.rectTransform.sizeDelta = new Vector2(480f, 48f);
        fade.saved = NewGroup(saved);
        fade.wheel = CreateWheel(saved.transform);

        var chapter = new GameObject("Chapter", typeof(RectTransform)).GetComponent<RectTransform>();
        chapter.SetParent(host.transform, false);
        chapter.anchorMin = chapter.anchorMax = chapter.pivot = new Vector2(0.5f, 1f);
        chapter.anchoredPosition = new Vector2(0f, -20f);
        fade.chapter = NewGroup(chapter);
        fade.chapterTitle = NewText("Title", chapter, ChapterSize, TextAlignmentOptions.Center);
        fade.chapterTitle.characterSpacing = 12f;
        fade.chapterTitle.fontStyle = FontStyles.UpperCase;
        PlaceUnder(fade.chapterTitle.rectTransform, 0f, 1600f, 40f);
        CreateBar(chapter, 58f);
        fade.chapterName = NewText("Name", chapter, ChapterNameSize, TextAlignmentOptions.Center);
        PlaceUnder(fade.chapterName.rectTransform, 72f, 1600f, 110f);
        return fade;
    }

    // two thin lines with a diamond between them
    private static void CreateBar(Transform parent, float top)
    {
        for (int side = -1; side <= 1; side++)
        {
            Image piece = NewImage("Bar", parent, Color.white);
            piece.gameObject.AddComponent<Outline>().effectColor = Color.black;
            piece.rectTransform.anchorMin = piece.rectTransform.anchorMax = new Vector2(0.5f, 1f);
            piece.rectTransform.anchoredPosition = new Vector2(side * (ChapterBarWidth * 0.5f + ChapterBarGem * 1.5f), -top);
            piece.rectTransform.sizeDelta = side == 0 ? Vector2.one * ChapterBarGem : new Vector2(ChapterBarWidth, 2f);
            if (side == 0) piece.rectTransform.localEulerAngles = Vector3.forward * 45f;
        }
    }

    private static void PlaceUnder(RectTransform rect, float top, float width, float height)
    {
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 1f);
        rect.anchoredPosition = new Vector2(0f, -top);
        rect.sizeDelta = new Vector2(width, height);
    }

    private static CanvasGroup NewGroup(Component on)
    {
        var own = on.gameObject.AddComponent<CanvasGroup>();
        own.alpha = 0f;
        own.blocksRaycasts = false;
        return own;
    }

    private static Image NewImage(string name, Transform parent, Color color)
    {
        var image = new GameObject(name, typeof(Image)).GetComponent<Image>();
        image.transform.SetParent(parent, false);
        image.color = color;
        image.raycastTarget = false;
        return image;
    }

    private static TMP_Text NewText(string name, Transform parent, float size, TextAlignmentOptions alignment)
    {
        var text = new GameObject(name, typeof(TextMeshProUGUI)).GetComponent<TextMeshProUGUI>();
        text.transform.SetParent(parent, false);
        if (Player.Runner != null) text.font = Player.Runner.BubblePrefab.Font;
        text.fontSize = size;
        text.alignment = alignment;
        text.raycastTarget = false;
        return text;
    }

    private static Transform CreateWheel(Transform parent)
    {
        var wheel = new GameObject("Wheel", typeof(RectTransform)).GetComponent<RectTransform>();
        wheel.SetParent(parent, false);
        wheel.anchorMin = wheel.anchorMax = new Vector2(1f, 0.5f);
        wheel.anchoredPosition = new Vector2(24f, 0f);
        wheel.sizeDelta = Vector2.zero;
        for (int i = 0; i < WheelDots; i++)
        {
            Image dot = NewImage("Dot", wheel, new Color(1f, 1f, 1f, (i + 1f) / WheelDots));
            float angle = -i * 360f / WheelDots;
            dot.rectTransform.sizeDelta = Vector2.one * WheelDotSize;
            dot.rectTransform.localEulerAngles = Vector3.forward * angle;
            dot.rectTransform.anchoredPosition = Quaternion.Euler(0f, 0f, angle) * Vector3.up * WheelRadius;
        }
        return wheel;
    }
}
