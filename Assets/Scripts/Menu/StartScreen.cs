using System.Collections;
using FMODUnity;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;

// the title art over the frozen game until a key is pressed, then it fades out and the intro starts. waits for FMOD's
// banks first (they download on the web) so the intro theme plays, and the key press is the gesture browsers want
// before audio. turn it off in the scene to go straight to the intro
public class StartScreen : MonoBehaviour
{
    [SerializeField] CanvasGroup group;
    [SerializeField] TMP_Text prompt;
    [SerializeField] float pulseSpeed = 1.2f;
    [SerializeField] float fadeSeconds = 1f;

    private static StartScreen instance;

    public static bool Showing => instance != null;

    private static bool Pressed => Keyboard.current != null && Keyboard.current.anyKey.wasPressedThisFrame
        || Gamepad.current != null && (Gamepad.current.startButton.wasPressedThisFrame || Gamepad.current.buttonSouth.wasPressedThisFrame);

    void Awake() => instance = this;

    IEnumerator Start()
    {
        ScreenFade.To(1f); // so it fades out to black, where the intro begins
        CharacterTime.SetState(TimeState.Frozen);
        while (!RuntimeManager.HaveAllBanksLoaded || !Pressed)
        {
            prompt.alpha = RuntimeManager.HaveAllBanksLoaded ? Mathf.Lerp(0.25f, 1f, Mathf.PingPong(Time.unscaledTime * pulseSpeed, 1f)) : 0f;
            yield return null;
        }
        prompt.alpha = 1f;
        for (float t = 0f; t < fadeSeconds; t += Time.unscaledDeltaTime)
        {
            group.alpha = 1f - t / fadeSeconds;
            yield return null;
        }
        // the intro unfreezes the game; without one it's left to us
        if (FindAnyObjectByType<Intro>() == null)
        {
            CharacterTime.SetState(TimeState.Running);
            ScreenFade.To(0f, fadeSeconds, saving: true);
        }
        Destroy(gameObject);
    }
}
