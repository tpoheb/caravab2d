using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

/// <summary>Следит за фишкой игрока с фиксированным ракурсом и управляемым масштабом.</summary>
[ExecuteAlways]
[RequireComponent(typeof(Camera))]
public sealed class TabletopCameraRig : MonoBehaviour
{
    [Header("Слежение за игроком")]
    [SerializeField] private Transform _followTarget;
    [SerializeField] private Vector3 _followOffset = new Vector3(0, .45f, 0);

    [Header("Обзор доски вне Play Mode")]
    [SerializeField] private Vector3 _target = new Vector3(0, .25f, 0);

    [Header("Ракурс и масштаб")]
    [SerializeField, Range(30, 89)] private float _pitch = 52;
    [SerializeField] private float _yaw;
    [SerializeField, Range(8, 42)] private float _distance = 28;
    [SerializeField, Range(25, 60)] private float _fieldOfView = 36;
    [SerializeField] private bool _orthographic;

    [Header("Масштабирование колесом")]
    [Tooltip("Чувствительность приближения и отдаления. Уменьшите значение для более медленного масштаба.")]
    [SerializeField, Min(0), InspectorName("Скорость колеса")] private float _zoomSpeed = .0012f;

    private Camera _camera;

    public Transform FollowTarget
    {
        get => _followTarget;
        set { _followTarget = value; ApplyView(); }
    }

    private void OnEnable() { _camera = GetComponent<Camera>(); ApplyView(); }
    private void LateUpdate()
    {
        if (Application.isPlaying) ReadInput();
        ApplyView();
    }
    public void ResetView()
    {
        _target = new Vector3(0, .25f, 0); _pitch = 52; _yaw = 0;
        _distance = 28; _orthographic = false; ApplyView();
    }
    public void TopView()
    {
        ResetView(); _pitch = 89; _orthographic = true; ApplyView();
    }
    private void ReadInput()
    {
        var mouse = Mouse.current;
        if (mouse == null) return;
        // Колесо над интерфейсом принадлежит UI, а не камере карты.
        // LateUpdate выполняется после обновления указателя в EventSystem.
        if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject()) return;
        // Экспоненциальный масштаб одинаково работает с мышью и плавным скроллом.
        _distance *= Mathf.Exp(-mouse.scroll.ReadValue().y * _zoomSpeed);
    }
    public void ApplyView()
    {
        if (_camera == null) _camera = GetComponent<Camera>();
        _pitch = Mathf.Clamp(_pitch, 30, 89); _distance = Mathf.Clamp(_distance, 8, 42);
        var rotation = Quaternion.Euler(_pitch, _yaw, 0);
        float aspectScale = Mathf.Max(1, (16f / 9) / Mathf.Max(.1f, _camera.aspect));
        // В игре центр всегда связан с игроком, включая переходы и загрузку сохранения.
        var target = Application.isPlaying && _followTarget != null
            ? _followTarget.position + _followOffset : _target;
        transform.SetPositionAndRotation(target - rotation * Vector3.forward * (_distance * aspectScale), rotation);
        _camera.fieldOfView = _fieldOfView;
        _camera.orthographic = _orthographic;
        _camera.orthographicSize = _distance * .32f * aspectScale;
    }
}
