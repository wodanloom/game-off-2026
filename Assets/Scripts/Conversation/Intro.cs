using System.Collections;
using UnityEngine;
using UnityEngine.Serialization;

public class Intro : MonoBehaviour
{
    [SerializeField] SongLyrics lyrics;
    [SerializeField] Song song;
    [SerializeField] StarField stars;
    [SerializeField] CanvasGroup group;
    [Tooltip("Once every line is typed, the lyrics stay this long to be read. Space skips straight to the black.")]
    [SerializeField] float fullLyricsWaitSeconds = 3.5f;
    [Tooltip("Once the text is gone, the screen stays black this long (the stars fade out meanwhile, if any). 0: straight on.")]
    [SerializeField, FormerlySerializedAs("starSeconds")] float blackSeconds = 2.5f;
    [Tooltip("Then the black fades to the game over this long.")]
    [SerializeField] float fadeSeconds = 1.5f;

    IEnumerator Start()
    {
        GameMix.SetTheme(PlayerSounds.Get.introTheme); // before the wait, so the start screen's silence ends on it
        yield return new WaitWhile(() => StartScreen.Showing);
        if (!SaveGame.Continues) yield return Play(); // a loaded save goes straight back to the game
        CharacterTime.SetState(TimeState.Running);
        GameMix.SetTheme(null);
        ScreenFade.To(0f, fadeSeconds, saving: true);
        Destroy(gameObject);
    }

    private IEnumerator Play()
    {
        ScreenFade.To(1f);
        CharacterTime.SetState(TimeState.Frozen); // frozen, not paused: GameMix holds the pause snapshot, like the pause menu
        lyrics.Play(song, fullLyricsWaitSeconds);
        yield return new WaitWhile(() => lyrics.Playing);
        if (stars != null) stars.Die(blackSeconds);
        for (float t = 0f; t < blackSeconds; t += Time.unscaledDeltaTime)
        {
            group.alpha = 1f - t / blackSeconds;
            yield return null;
        }
    }
}
