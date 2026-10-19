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

    private void Start() => AddPawn(_player.gameObject, _playerMaterial);

    private void LateUpdate()
    {
        // Применяем привязку и после перезагрузки скриптов, и при настройке высоты в Play Mode.
        AlignPawn(_player.transform.Find("CaravanPawn"));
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

    private void AlignPawn(Transform pawn)
    {
        if (pawn == null || _pawnMesh == null) return;
        // У флага опора — основание древка в X/Z = 0. Полотнище смещает центр bounds вбок.
        // Сохраняем ось модели над центром клетки, корректируем только высоту нижнего края.
        pawn.localPosition = Vector3.up * (_surfaceHeight - _pawnMesh.bounds.min.y * pawn.localScale.y);
    }
}
