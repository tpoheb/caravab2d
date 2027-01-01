using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;

/// <summary>
/// Единственный NetworkManager приложения. Создаётся кодом при первом входе в сетевую комнату,
/// поэтому сцены MainMenu и TabletopCameraStudy не содержат сетевых объектов.
/// Запуском и остановкой сети управляет сетевая комната (пакет Multiplayer Services), а не этот класс.
/// </summary>
public static class OnlineNetwork
{
    public static NetworkManager EnsureNetworkManager()
    {
        if (NetworkManager.Singleton != null) return NetworkManager.Singleton;

        // Компоненты добавляются на неактивный объект: Awake менеджера должен увидеть готовую конфигурацию.
        var root = new GameObject("NetworkManager");
        root.SetActive(false);
        Object.DontDestroyOnLoad(root);
        var transport = root.AddComponent<UnityTransport>();
        var manager = root.AddComponent<NetworkManager>();
        manager.NetworkConfig = new NetworkConfig
        {
            // Версия 1 — подтверждение загрузки и проверка фазы и цели команды.
            ProtocolVersion = 1,
            NetworkTransport = transport,
            EnableSceneManagement = true,
            ConnectionApproval = false,
        };
        // Окно без фокуса продолжает обмен данными: две копии игры на одном компьютере не замирают.
        manager.RunInBackground = true;
        root.SetActive(true);
        return manager;
    }

    /// <summary>Аварийная остановка, если комната уже потеряна, а сеть всё ещё запущена.</summary>
    public static void ShutdownIfRunning()
    {
        var manager = NetworkManager.Singleton;
        if (manager != null && manager.IsListening && !manager.ShutdownInProgress) manager.Shutdown();
    }
}
