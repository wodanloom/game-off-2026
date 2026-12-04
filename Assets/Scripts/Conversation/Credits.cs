using System.Collections;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

public class Credits : MonoBehaviour
{
    [SerializeField] ConstellationCredits sky;
    [SerializeField] CanvasGroup group;
    [SerializeField] float blackSeconds = 1.5f;
    [Tooltip("The fade out once the sky is done.")]
    [SerializeField] float starSeconds = 2.5f;
    [SerializeField] string nextScene = "StoryComplexScene"; // back to its start screen

    private static Credits instance;
    private bool rolling;

    private static bool Skipped => Keyboard.current != null
        && (Keyboard.current.escapeKey.wasPressedThisFrame || Keyboard.current.enterKey.wasPressedThisFrame);

    void Awake() => instance = this;

    public static void Roll()
    {
        if (instance == null) Debug.LogWarning("No Credits in the scene.");
        else if (!instance.rolling) instance.StartCoroutine(instance.Rolling());
    }

    private IEnumerator Rolling()
    {
        rolling = true;
        // the main theme backwards under the credits; nothing rewinds here, so it's its own reverse too
        PlayerSounds.Theme main = PlayerSounds.Get.mainTheme;
        GameMix.SetTheme(new PlayerSounds.Theme { forward = main.reverse, reverse = main.reverse });
        CharacterTime.SetState(TimeState.Paused);
        ScreenFade.To(1f, blackSeconds);
        yield return new WaitForSecondsRealtime(blackSeconds);
        // a win starts the game over, saved at once so closing the tab during the credits is a new game too
        NpcWorld.Instance.ResetCycle(forgetsDevil: true, forgetsJournal: true);
        sky.Play();
        yield return new WaitWhile(() => sky.Playing && !Skipped);
        for (float t = 0f; t < starSeconds; t += Time.unscaledDeltaTime)
        {
            group.alpha = 1f - t / starSeconds;
            yield return null;
        }
        group.alpha = 0f;
        if (string.IsNullOrEmpty(nextScene)) yield break;
        Time.timeScale = 1f;
        CharacterTime.SetState(TimeState.Running);
        GameMix.SetTheme(null);
        SceneManager.LoadScene(nextScene);
    }
}
