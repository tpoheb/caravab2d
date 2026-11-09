using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>Проверки импортированных клипов и настоящих событий UI без смены сцены.</summary>
public static class UIAudioChecks
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    [MenuItem("Tools/Проверки/Звуки интерфейса — ресурсы")]
    public static void Run()
    {
        var config = Resources.Load<UIAudioConfig>("UIAudioConfig");
        Require(config != null, "Набор звуков доступен через Resources.");
        Require(!config.TryGet(UIAudioCue.None, out _, out _), "Пустое событие не воспроизводится.");
        foreach (UIAudioCue cue in Enum.GetValues(typeof(UIAudioCue)))
        {
            if (cue == UIAudioCue.None) continue;
            Require(config.TryGet(cue, out var clip, out float volume), $"Назначен клип: {cue}.");
            Require(clip.channels == 1 && clip.length > .02f && clip.length < 1f && volume > 0 && volume <= 1,
                $"Короткий монофонический клип и допустимая громкость: {cue}.");
            var samples = new float[clip.samples * clip.channels];
            Require(clip.GetData(samples, 0), $"Доступны декодированные данные: {cue}.");
            float peak = 0f;
            foreach (float sample in samples)
            {
                Require(!float.IsNaN(sample) && !float.IsInfinity(sample), "Конечные значения отсчётов.");
                peak = Mathf.Max(peak, Mathf.Abs(sample));
            }
            Require(peak > .01f && peak < .99f, $"Клип не пустой и имеет запас до перегрузки: {cue}.");
        }

        var root = new GameObject("UIAudioAssetChecks") { hideFlags = HideFlags.HideAndDontSave };
        try
        {
            var button = new GameObject("TestButton", typeof(RectTransform), typeof(Button)).GetComponent<Button>();
            button.transform.SetParent(root.transform, false);
            UIButtonSound.AttachHierarchy(root);
            UIButtonSound.AttachHierarchy(root);
            Require(button.GetComponents<UIButtonSound>().Length == 1, "Повторное подключение не дублирует компонент.");
            button.onClick.RemoveAllListeners();
            Require(button.GetComponent<UIButtonSound>() != null, "Очистка onClick не удаляет озвучивание.");
        }
        finally { UnityEngine.Object.DestroyImmediate(root); }
        Debug.Log("UI_AUDIO_ASSET_CHECKS_PASSED");
    }

    [MenuItem("Tools/Проверки/Звуки интерфейса — ввод и пауза (Play Mode)", true)]
    private static bool CanRunInput() => Application.isPlaying && UIAudioService.Instance != null;

    [MenuItem("Tools/Проверки/Звуки интерфейса — ввод и пауза (Play Mode)")]
    public static void RunInput()
    {
        Require(Application.isPlaying && UIAudioService.Instance != null, "Запустите Play Mode.");
        Require(ApplicationFlow.Instance == null || !ApplicationFlow.Instance.IsRestoring, "Дождитесь окончания загрузки.");
        Run();
        var service = UIAudioService.Instance;
        var source = service.GetComponent<AudioSource>();
        var played = (Dictionary<UIAudioCue, float>)Field("_lastPlayed").GetValue(service);
        var flush = typeof(UIAudioService).GetMethod("LateUpdate", Private);
        var root = new GameObject("UIAudioInputChecks") { hideFlags = HideFlags.HideAndDontSave };
        float previousVolume = AudioListener.volume, previousTime = Time.timeScale;
        bool previousPause = AudioListener.pause;
        try
        {
            Require(source.ignoreListenerPause && !source.ignoreListenerVolume && source.spatialBlend == 0f,
                "Источник двумерный, работает на паузе и учитывает общую громкость.");
            Require(UnityEngine.Object.FindObjectsByType<UIAudioService>(FindObjectsInactive.Include).Length == 1,
                "В загруженной игре один сервис UI.");
            foreach (var sceneButton in UnityEngine.Object.FindObjectsByType<Button>(FindObjectsInactive.Include))
                Require(sceneButton.GetComponent<UIButtonSound>() != null,
                    $"Подключена кнопка сцены или меню: {sceneButton.name}.");
            var button = new GameObject("InputButton", typeof(RectTransform), typeof(Button)).GetComponent<Button>();
            button.transform.SetParent(root.transform, false);
            UIButtonSound.AttachHierarchy(root);
            UIButtonSound.AttachHierarchy(root);
            button.onClick.RemoveAllListeners();
            int actions = 0;
            button.onClick.AddListener(() => actions++);
            var pointer = new PointerEventData(EventSystem.current) { button = PointerEventData.InputButton.Left };
            var submit = new BaseEventData(EventSystem.current);

            Reset();
            ExecuteEvents.Execute(button.gameObject, pointer, ExecuteEvents.pointerClickHandler);
            flush.Invoke(service, null);
            Require(actions == 1 && played.Count == 1 && played.ContainsKey(UIAudioCue.Click),
                "Мышь: один щелчок и одно действие после очистки onClick и повторного подключения.");

            Reset();
            ExecuteEvents.Execute(button.gameObject, submit, ExecuteEvents.submitHandler);
            flush.Invoke(service, null);
            Require(actions == 2 && played.ContainsKey(UIAudioCue.Click), "Клавиатурное подтверждение озвучено.");

            Reset(); button.interactable = false;
            ExecuteEvents.Execute(button.gameObject, pointer, ExecuteEvents.pointerClickHandler);
            ExecuteEvents.Execute(button.gameObject, submit, ExecuteEvents.submitHandler);
            flush.Invoke(service, null);
            Require(actions == 2 && played.Count == 0, "Недоступная кнопка не действует и не звучит.");
            button.interactable = true;

            Reset();
            var group = root.AddComponent<CanvasGroup>(); group.interactable = false;
            ExecuteEvents.Execute(button.gameObject, pointer, ExecuteEvents.pointerUpHandler);
            ExecuteEvents.Execute(button.gameObject, pointer, ExecuteEvents.pointerClickHandler);
            ExecuteEvents.Execute(button.gameObject, submit, ExecuteEvents.updateSelectedHandler);
            ExecuteEvents.Execute(button.gameObject, submit, ExecuteEvents.submitHandler);
            flush.Invoke(service, null);
            Require(actions == 2 && played.Count == 0, "Запрет взаимодействия родительским CanvasGroup учитывается.");
            group.interactable = true;

            Reset(); pointer.button = PointerEventData.InputButton.Right;
            ExecuteEvents.Execute(button.gameObject, pointer, ExecuteEvents.pointerClickHandler);
            flush.Invoke(service, null);
            Require(actions == 2 && played.Count == 0, "Правая кнопка мыши не вызывает щелчок.");
            pointer.button = PointerEventData.InputButton.Left;

            Reset();
            button.onClick.RemoveAllListeners();
            button.onClick.AddListener(() => button.interactable = false);
            ExecuteEvents.Execute(button.gameObject, pointer, ExecuteEvents.pointerUpHandler);
            ExecuteEvents.Execute(button.gameObject, pointer, ExecuteEvents.pointerClickHandler);
            flush.Invoke(service, null);
            Require(!button.interactable && played.ContainsKey(UIAudioCue.Click),
                "Мышь: действие, сразу блокирующее кнопку, сохраняет щелчок.");
            button.interactable = true;
            Reset();
            ExecuteEvents.Execute(button.gameObject, submit, ExecuteEvents.updateSelectedHandler);
            ExecuteEvents.Execute(button.gameObject, submit, ExecuteEvents.submitHandler);
            flush.Invoke(service, null);
            Require(!button.interactable && played.ContainsKey(UIAudioCue.Click),
                "Submit: действие, сразу блокирующее кнопку, сохраняет щелчок.");
            button.interactable = true;

            foreach (bool resultFirst in new[] { false, true })
            {
                Reset();
                UIAudioService.Play(resultFirst ? UIAudioCue.Success : UIAudioCue.Click);
                UIAudioService.Play(resultFirst ? UIAudioCue.Click : UIAudioCue.Success);
                flush.Invoke(service, null);
                Require(played.Count == 1 && played.ContainsKey(UIAudioCue.Success),
                    "Результат заменяет щелчок независимо от порядка обработчиков.");
            }

            Reset(); AudioListener.pause = true; Time.timeScale = 0;
            UIAudioService.Play(UIAudioCue.Reject);
            Require(played.ContainsKey(UIAudioCue.Reject), "Отказ обрабатывается при паузе и нулевом масштабе времени.");
            AudioListener.volume = 0;
            UIAudioService.Play(UIAudioCue.Open);
            Require(AudioListener.volume == 0 && !source.ignoreListenerVolume, "UI не обходит отключение общей громкости.");

            Reset();
            button.onClick.RemoveAllListeners();
            button.onClick.AddListener(() => root.SetActive(false));
            ExecuteEvents.Execute(button.gameObject, pointer, ExecuteEvents.pointerClickHandler);
            flush.Invoke(service, null);
            Require(!root.activeSelf && played.ContainsKey(UIAudioCue.Click), "Закрытие окна в обработчике не теряет щелчок.");
            Debug.Log("UI_AUDIO_INPUT_CHECKS_PASSED");
        }
        finally
        {
            AudioListener.volume = previousVolume; AudioListener.pause = previousPause; Time.timeScale = previousTime;
            Reset(); UnityEngine.Object.DestroyImmediate(root);
        }

        void Reset()
        {
            source.Stop(); played.Clear();
            Field("_pendingClickFrame").SetValue(service, -1);
            Field("_feedbackFrame").SetValue(service, -1);
        }
    }

    private static FieldInfo Field(string name) => typeof(UIAudioService).GetField(name, Private);
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("Проверка звуков UI: " + message);
    }
}
