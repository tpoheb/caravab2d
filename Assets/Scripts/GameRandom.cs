using UnityEngine;

/// <summary>
/// Игровая случайность: колода, кубик, бой, рука, потери команды и зерно хода ИИ.
/// Одиночная игра использует общее состояние UnityEngine.Random, как раньше (проверки задают его через InitState).
/// Сетевая партия включает изоляцию: игровая последовательность хранится отдельно, и посторонние вызовы
/// UnityEngine.Random (сетевые пакеты, плагины) не сдвигают её. Все компьютеры партии получают одинаковые броски.
/// </summary>
public static class GameRandom
{
    private static Random.State _state;

    /// <summary>Игровая последовательность хранится отдельно от UnityEngine.Random.</summary>
    public static bool IsIsolated { get; private set; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => IsIsolated = false;

    /// <summary>Включает или выключает изоляцию; при включении продолжает текущую последовательность.</summary>
    public static void SetIsolated(bool isolated)
    {
        if (isolated && !IsIsolated) _state = Random.state;
        IsIsolated = isolated;
    }

    /// <summary>Состояние игровой последовательности; его хранит сохранение и снимок сетевой партии.</summary>
    public static Random.State State
    {
        get => IsIsolated ? _state : Random.state;
        set { if (IsIsolated) _state = value; else Random.state = value; }
    }

    /// <summary>Целое число в [min, max), как UnityEngine.Random.Range(int, int).</summary>
    public static int Range(int min, int max)
    {
        if (!IsIsolated) return Random.Range(min, max);
        var outer = Random.state;
        Random.state = _state;
        int result = Random.Range(min, max);
        _state = Random.state;
        Random.state = outer;
        return result;
    }

    /// <summary>Число в [0, 1], как UnityEngine.Random.value.</summary>
    public static float Value
    {
        get
        {
            if (!IsIsolated) return Random.value;
            var outer = Random.state;
            Random.state = _state;
            float result = Random.value;
            _state = Random.state;
            Random.state = outer;
            return result;
        }
    }
}
