using System.Collections;
using UnityEngine;

/// <summary>Периодически включает эффект, сохраняя естественное затухание живых частиц.</summary>
[RequireComponent(typeof(ParticleSystem))]
public sealed class MapParticleInterval : MonoBehaviour
{
    [SerializeField, Min(0)] private float _initialDelay = 5;
    [SerializeField, Min(.1f)] private float _activeSeconds = 12;
    [SerializeField, Min(0)] private float _pauseSeconds = 25;
    private ParticleSystem _system;
    private Coroutine _routine;

    private void OnEnable()
    {
        _system = GetComponent<ParticleSystem>();
        _system.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        _routine = StartCoroutine(Cycle());
    }

    private IEnumerator Cycle()
    {
        yield return new WaitForSeconds(Mathf.Max(0, _initialDelay));
        while (true)
        {
            _system.Play(true);
            yield return new WaitForSeconds(Mathf.Max(.1f, _activeSeconds));
            _system.Stop(true, ParticleSystemStopBehavior.StopEmitting);
            yield return new WaitForSeconds(Mathf.Max(0, _pauseSeconds));
        }
    }

    private void OnDisable()
    {
        if (_routine != null) StopCoroutine(_routine);
        if (_system != null) _system.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
    }
}
