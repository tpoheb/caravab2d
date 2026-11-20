using System.Collections.Generic;
using UnityEngine;

/// <summary>Подгоняет фишки караванов под масштаб доски, не меняя правила движения.</summary>
[DefaultExecutionOrder(200)]
public sealed class TabletopTokenVisuals : MonoBehaviour
{
    [SerializeField] private PlayerToken _player;
    [SerializeField] private AITurnManager _aiTurns;
    [SerializeField] private Mesh _pawnMesh;
    [SerializeField] private Material _playerMaterial;
    [SerializeField] private Material _aiMaterial;
    [Tooltip("Высота поверхности клетки над точкой её размещения.")]
    [SerializeField, Min(0), InspectorName("Высота поверхности клетки")] private float _surfaceHeight = .11f;
    private readonly HashSet<AITrader> _configured = new();
    // Игроки за одним компьютером: фишки неактивных мест и их материалы в цветах миникарты.
    private readonly List<Transform> _seatPawns = new();
    private readonly List<Material> _seatMaterials = new();
    private GameManager _seatSource;

    private void Start() => AddPawn(_player.gameObject, _playerMaterial);

    private void OnDestroy()
    {
        if (_seatSource != null) _seatSource.SeatChanged -= RefreshSeats;
        foreach (var material in _seatMaterials) if (material != null) Destroy(material);
    }

    private void LateUpdate()
    {
        BindSeats();
        // Применяем привязку и после перезагрузки скриптов, и при настройке высоты в Play Mode.
        AlignPawn(_player.transform.Find("CaravanPawn"));
        foreach (var pawn in _seatPawns) if (pawn != null) AlignPawn(pawn.Find("CaravanPawn"));
        foreach (var trader in _aiTurns.AiTraders)
        {
            if (trader == null) continue;
            if (_configured.Add(trader))
            {
                AddPawn(trader.gameObject, _aiMaterial);
                if (trader.CurrentCity != null && !trader.GetComponent<PathController>().HasActivePath)
                    trader.transform.position = trader.CurrentCity.transform.position;
            }
            AlignPawn(trader.transform.Find("CaravanPawn"));
        }
    }

    private void AddPawn(GameObject token, Material material)
    {
        foreach (var renderer in token.GetComponentsInChildren<Renderer>(true)) renderer.enabled = false;
        foreach (var collider in token.GetComponentsInChildren<Collider>(true)) collider.enabled = false;
        token.transform.localScale = Vector3.one;
        var pawn = token.transform.Find("CaravanPawn");
        if (pawn == null)
        {
            pawn = new GameObject("CaravanPawn", typeof(MeshFilter), typeof(MeshRenderer)).transform;
            pawn.SetParent(token.transform, false);
        }
        pawn.localScale = new Vector3(.3f, .4f, .3f);
        pawn.GetComponent<MeshFilter>().sharedMesh = _pawnMesh;
        var pawnRenderer = pawn.GetComponent<MeshRenderer>();
        pawnRenderer.sharedMaterial = material;
        pawnRenderer.enabled = true;
        AlignPawn(pawn);
    }

    private void BindSeats()
    {
        var game = GameManager.Instance;
        if (game == _seatSource) return;
        if (_seatSource != null) _seatSource.SeatChanged -= RefreshSeats;
        _seatSource = game;
        if (game == null) return;
        game.SeatChanged += RefreshSeats;
        RefreshSeats();
    }

    /// <summary>
    /// PlayerToken показывает активное место в его цвете; остальные места стоят там, где закончили ход.
    /// Как и фишка активного игрока, фишка места в городе скрыта.
    /// </summary>
    private void RefreshSeats()
    {
        var game = _seatSource;
        if (game == null) return;
        var live = _player.transform.Find("CaravanPawn");
        if (live != null) live.GetComponent<MeshRenderer>().sharedMaterial = SeatMaterial(game.ActiveSeat);
        for (int seat = 0; seat < GameManager.MaxSeats; seat++)
        {
            var state = seat == game.ActiveSeat ? null : game.StoredSeat(seat);
            bool show = state != null && state.started && state.playerVisible;
            while (_seatPawns.Count <= seat) _seatPawns.Add(null);
            if (_seatPawns[seat] == null)
            {
                if (!show) continue;
                var root = new GameObject("SeatPawn" + (seat + 1));
                AddPawn(root, SeatMaterial(seat));
                _seatPawns[seat] = root.transform;
            }
            _seatPawns[seat].gameObject.SetActive(show);
            if (show) _seatPawns[seat].position = state.playerPosition;
        }
    }

    private Material SeatMaterial(int seat)
    {
        if (seat == 0 || _playerMaterial == null) return _playerMaterial;
        while (_seatMaterials.Count <= seat) _seatMaterials.Add(null);
        if (_seatMaterials[seat] == null)
            _seatMaterials[seat] = new Material(_playerMaterial) { name = "SeatPawn" + (seat + 1), color = MapCaravanLayer.CaravanColor(seat) };
        return _seatMaterials[seat];
    }

    private void AlignPawn(Transform pawn)
    {
        if (pawn == null || _pawnMesh == null) return;
        // У флага опора — основание древка в X/Z = 0. Полотнище смещает центр bounds вбок.
        // Сохраняем ось модели над центром клетки, корректируем только высоту нижнего края.
        pawn.localPosition = Vector3.up * (_surfaceHeight - _pawnMesh.bounds.min.y * pawn.localScale.y);
    }
}
