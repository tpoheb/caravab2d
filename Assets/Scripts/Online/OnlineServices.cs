using System;
using System.Threading;
using System.Threading.Tasks;
using Unity.Services.Authentication;
using Unity.Services.Core;
using UnityEngine;

/// <summary>
/// Подключение к Unity Gaming Services и анонимный вход. Выполняется один раз перед первой сетевой комнатой.
/// Несколько копий игры на одном компьютере (Editor, виртуальные игроки, собранный exe) получают разные
/// профили входа: иначе они делят одну учётную запись из PlayerPrefs и сервис считает их одним игроком.
/// </summary>
public static class OnlineServices
{
    private const int MaxLocalSlots = 8;
    private static Task _signIn;
#pragma warning disable CS0414 // Ссылка держит мьютекс слота до конца процесса, читать её не нужно.
    private static Mutex _slotMutex;
#pragma warning restore CS0414
    private static bool _slotResolved;

    /// <summary>Профиль входа этой копии игры; null — основной профиль (первая копия на компьютере).</summary>
    public static string Profile { get; private set; }

    public static bool IsSignedIn =>
        UnityServices.State == ServicesInitializationState.Initialized && AuthenticationService.Instance.IsSignedIn;

    // Слот профиля и мьютекс живут весь процесс; сбрасывается только незавершённая попытка входа.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => _signIn = null;

    /// <summary>Инициализирует сервисы и входит анонимно. Повторный вызов после успеха ничего не делает.</summary>
    public static Task EnsureSignedInAsync()
    {
        if (_signIn == null || _signIn.IsFaulted || _signIn.IsCanceled) _signIn = SignInAsync();
        return _signIn;
    }

    private static async Task SignInAsync()
    {
        if (string.IsNullOrEmpty(Application.cloudProjectId))
            throw new InvalidOperationException(
                "Проект не привязан к Unity Cloud. Привяжите его в Edit → Project Settings → Services.");

        string profile = ResolveProfile();
        if (UnityServices.State != ServicesInitializationState.Initialized)
        {
            var options = new InitializationOptions();
            if (profile != null) options.SetProfile(profile);
            await UnityServices.InitializeAsync(options);
        }
        else if (!AuthenticationService.Instance.IsSignedIn && profile != null &&
                 AuthenticationService.Instance.Profile != profile)
            AuthenticationService.Instance.SwitchProfile(profile);

        if (!AuthenticationService.Instance.IsSignedIn)
            await AuthenticationService.Instance.SignInAnonymouslyAsync();
        GameLog.Info($"[Online] Вход выполнен: {AuthenticationService.Instance.PlayerId}, профиль {profile ?? "основной"}.");
    }

    /// <summary>
    /// Первая копия игры на компьютере занимает слот 0 и основной профиль, следующие — slot1, slot2...
    /// Слот удерживается именованным мьютексом до завершения процесса.
    /// </summary>
    private static string ResolveProfile()
    {
        if (_slotResolved) return Profile;
        _slotResolved = true;
        try
        {
            for (int slot = 0; slot < MaxLocalSlots; slot++)
            {
                var mutex = new Mutex(false, "caravan2d-online-slot-" + slot);
                bool owned;
                try { owned = mutex.WaitOne(0); }
                catch (AbandonedMutexException) { owned = true; }
                if (!owned) { mutex.Dispose(); continue; }
                _slotMutex = mutex;
                Profile = slot == 0 ? null : "slot" + slot;
                return Profile;
            }
        }
        catch (Exception exception)
        {
            // Платформы без именованных мьютексов работают с основным профилем.
            Debug.LogWarning("[Online] Не удалось определить локальный слот игрока: " + exception.Message);
            return Profile = null;
        }
        return Profile = "p" + Guid.NewGuid().ToString("N").Substring(0, 12);
    }
}
