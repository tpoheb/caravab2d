using UnityEngine;

/// <summary>Ведёт частицы по ломаной в локальной плоскости XZ. Точки задаются вдоль русла.</summary>
[RequireComponent(typeof(ParticleSystem))]
public sealed class MapParticlePath : MonoBehaviour
{
    [SerializeField, Tooltip("Путь от истока к устью в локальных координатах.")]
    private Vector3[] _points = { Vector3.zero, new Vector3(0, 0, 2), new Vector3(1, 0, 4) };
    [SerializeField, Min(0), Tooltip("Ширина распределения центров частиц. Учитывайте размер самого спрайта.")]
    private float _width = .15f;
    [SerializeField, Tooltip("Распределять новые частицы по всей длине пути.")]
    private bool _spreadAlongPath = true;
    [SerializeField] private bool _alignToPath = true;

    private ParticleSystem _system;
    private ParticleSystem.Particle[] _particles;
    private float[] _distances;
    private float _length;

    private void Awake() => _system = GetComponent<ParticleSystem>();
    private void OnEnable() => RebuildPath();
    private void OnValidate()
    {
        _width = Mathf.Max(0, _width);
        RebuildPath();
    }

    private void RebuildPath()
    {
        _length = 0;
        if (_points == null || _points.Length < 2) return;
        _distances = new float[_points.Length];
        for (int i = 1; i < _points.Length; i++)
        {
            _length += Vector3.Distance(_points[i - 1], _points[i]);
            _distances[i] = _length;
        }
    }

    private void LateUpdate()
    {
        if (_system == null || _length <= .0001f) return;
        var main = _system.main;
        if (_particles == null || _particles.Length < main.maxParticles)
            _particles = new ParticleSystem.Particle[main.maxParticles];
        int count = _system.GetParticles(_particles);
        for (int i = 0; i < count; i++)
        {
            var particle = _particles[i];
            float age = 1 - particle.remainingLifetime / Mathf.Max(.001f, particle.startLifetime);
            float phase = _spreadAlongPath ? Fraction(particle.randomSeed) : 0;
            float distance = Mathf.Repeat(age + phase, 1) * _length;
            int segment = 1;
            while (segment < _distances.Length - 1 && _distances[segment] < distance) segment++;
            Vector3 direction = (_points[segment] - _points[segment - 1]).normalized;
            float t = Mathf.InverseLerp(_distances[segment - 1], _distances[segment], distance);
            Vector3 side = Vector3.Cross(Vector3.up, direction).normalized;
            Vector3 position = Vector3.Lerp(_points[segment - 1], _points[segment], t)
                + side * ((Fraction(particle.randomSeed ^ 0x9e3779b9u) - .5f) * _width);
            // Поддерживаем выбранное пользователем пространство симуляции.
            Vector3 world = transform.TransformPoint(position);
            Transform space = main.simulationSpace == ParticleSystemSimulationSpace.Custom
                ? main.customSimulationSpace : transform;
            particle.position = main.simulationSpace == ParticleSystemSimulationSpace.World
                ? world : (space != null ? space.InverseTransformPoint(world) : position);
            particle.velocity = Vector3.zero;
            if (_alignToPath)
                particle.rotation3D = new Vector3(90, 0, -Mathf.Atan2(direction.x, direction.z) * Mathf.Rad2Deg);
            _particles[i] = particle;
        }
        _system.SetParticles(_particles, count);
    }

    private static float Fraction(uint seed)
    {
        unchecked { seed ^= seed >> 16; seed *= 0x7feb352du; seed ^= seed >> 15; }
        return (seed & 0x00ffffffu) / 16777216f;
    }

    private void OnDrawGizmosSelected()
    {
        if (_points == null) return;
        Gizmos.color = Color.cyan;
        for (int i = 0; i < _points.Length; i++)
        {
            Vector3 point = transform.TransformPoint(_points[i]);
            Gizmos.DrawWireSphere(point, .06f);
            if (i > 0) Gizmos.DrawLine(transform.TransformPoint(_points[i - 1]), point);
        }
    }
}
