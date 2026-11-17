using System.Diagnostics;

/// <summary>
/// Информационные логи игры. Вызовы остаются в Editor и отладочных сборках (Development Build),
/// а в обычной сборке компилятор удаляет их целиком — вместе с построением строк сообщения.
/// Предупреждения и ошибки пишутся напрямую через Debug.LogWarning / Debug.LogError.
/// </summary>
public static class GameLog
{
    [Conditional("UNITY_EDITOR"), Conditional("DEVELOPMENT_BUILD")]
    public static void Info(object message) => UnityEngine.Debug.Log(message);

    [Conditional("UNITY_EDITOR"), Conditional("DEVELOPMENT_BUILD")]
    public static void Info(object message, UnityEngine.Object context) => UnityEngine.Debug.Log(message, context);
}
