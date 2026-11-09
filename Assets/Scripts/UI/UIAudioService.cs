using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>Общий двумерный звук UI, включая меню во время паузы.</summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(AudioSource))]
public sealed class UIAudioService : MonoBehaviour
{
    public static UIAudioService Instance { get; private set; }
    [SerializeField, InspectorName("Набор звуков")] private UIAudioConfig _config;
    private AudioSource _source;
    private readonly Dictionary<UIAudioCue, float> _lastPlayed = new();
    private int _pendingClickFrame = -1;
    private int _feedbackFrame = -1;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => Instance = null;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Bootstrap()
    {
        if (Instance == null) new GameObject("UIAudioService").AddComponent<UIAudioService>();
    }

    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
        DontDestroyOnLoad(gameObject);
        _config ??= Resources.Load<UIAudioConfig>("UIAudioConfig");
        _source = GetComponent<AudioSource>();
        _source.playOnAwake = false;
        _source.loop = false;
        _source.spatialBlend = 0f;
        _source.ignoreListenerPause = true;
        _source.volume = 1f;
        _source.priority = 32;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    private void OnDestroy()
    {
        if (Instance != this) return;
        SceneManager.sceneLoaded -= OnSceneLoaded;
        Instance = null;
    }

    private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        foreach (var root in scene.GetRootGameObjects()) UIButtonSound.AttachHierarchy(root);
    }

    public static void Play(UIAudioCue cue)
    {
        // Editor-проверки игровых систем не создают звук и постоянные объекты.
        if (!Application.isPlaying || Instance == null || cue == UIAudioCue.None) return;
        if (ApplicationFlow.Instance != null && ApplicationFlow.Instance.IsRestoring) return;
        var service = Instance;
        if (cue == UIAudioCue.Click)
        {
            // Окно или результат сделки заменяют щелчок независимо от порядка обработчиков Button.
            service._pendingClickFrame = Time.frameCount;
            return;
        }
        if (cue != UIAudioCue.Hover) service._feedbackFrame = Time.frameCount;
        service.PlayNow(cue);
    }

    private void LateUpdate()
    {
        if (_pendingClickFrame >= 0 && _pendingClickFrame != _feedbackFrame)
            PlayNow(UIAudioCue.Click);
        _pendingClickFrame = -1;
    }

    private void PlayNow(UIAudioCue cue)
    {
        if (_config == null || !_config.TryGet(cue, out var clip, out float volume)) return;
        float now = Time.unscaledTime;
        // Защита от повторных запросов одной панели и слишком частого наведения.
        float interval = cue == UIAudioCue.Hover ? 0.10f : 0.04f;
        if (_lastPlayed.TryGetValue(cue, out float previous) && now - previous < interval) return;
        _lastPlayed[cue] = now;
        _source.PlayOneShot(clip, volume);
    }

    /// <summary>Звук только при настоящем изменении видимости окна.</summary>
    public static void SetPanelActive(GameObject panel, bool active)
    {
        if (panel == null || panel.activeSelf == active) return;
        panel.SetActive(active);
        Play(active ? UIAudioCue.Open : UIAudioCue.Close);
    }
}
