using System;
using UnityEngine;

public enum UIAudioCue
{
    [InspectorName("Нет")] None,
    [InspectorName("Нажатие")] Click,
    [InspectorName("Наведение")] Hover,
    [InspectorName("Открытие")] Open,
    [InspectorName("Закрытие")] Close,
    [InspectorName("Успех")] Success,
    [InspectorName("Отказ")] Reject
}

/// <summary>Клипы интерфейса и их относительная громкость.</summary>
[CreateAssetMenu(fileName = "UIAudioConfig", menuName = "1000 Дорог/Звуки интерфейса")]
public sealed class UIAudioConfig : ScriptableObject
{
    [Serializable]
    private sealed class Sound
    {
        [InspectorName("Событие")] public UIAudioCue cue;
        [InspectorName("Клип")] public AudioClip clip;
        [InspectorName("Громкость"), Range(0f, 1f)] public float volume = 1f;
    }

    [SerializeField, InspectorName("Громкость интерфейса"), Range(0f, 1f)] private float _volume = 0.65f;
    [SerializeField, InspectorName("Звуки")] private Sound[] _sounds = Array.Empty<Sound>();

    public bool TryGet(UIAudioCue cue, out AudioClip clip, out float volume)
    {
        clip = null; volume = 0f;
        if (cue == UIAudioCue.None || _sounds == null) return false;
        foreach (var sound in _sounds)
        {
            if (sound == null || sound.cue != cue || sound.clip == null) continue;
            clip = sound.clip;
            volume = Mathf.Clamp01(_volume) * Mathf.Clamp01(sound.volume);
            return true;
        }
        return false;
    }
}
