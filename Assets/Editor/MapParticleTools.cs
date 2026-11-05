using UnityEditor;
using UnityEngine;

/// <summary>Создаёт редактируемые заготовки. Не меняет параметры частиц в рантайме.</summary>
public static class MapParticleTools
{
    [MenuItem("Tools/Карта/Эффекты/Море")]
    private static void Sea() => Create("SeaWaves", 0);
    [MenuItem("Tools/Карта/Эффекты/Река")]
    private static void River() => Create("RiverFlow", 1);
    [MenuItem("Tools/Карта/Эффекты/Птицы")]
    private static void Birds() => Create("BirdFlock", 2);
    [MenuItem("Tools/Карта/Эффекты/Песчаная буря")]
    private static void Storm() => Create("Sandstorm", 3);

    private static void Create(string name, int kind)
    {
        var go = new GameObject(name);
        Undo.RegisterCreatedObjectUndo(go, "Создать эффект карты");
        if (Selection.activeTransform != null)
            go.transform.SetParent(Selection.activeTransform, false);
        go.transform.localPosition = new Vector3(0, kind == 2 ? 1.5f : .08f, 0);
        var system = go.AddComponent<ParticleSystem>();
        system.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = system.main;
        main.loop = true;
        main.playOnAwake = kind != 3;
        main.simulationSpace = ParticleSystemSimulationSpace.Local;
        main.maxParticles = kind == 2 ? 14 : 160;
        main.startLifetime = kind == 1 ? 10 : kind == 3 ? 7 : 5;
        main.startSpeed = 0;
        main.startSize = kind == 2 ? .15f : kind == 3 ? 1.8f : .2f;
        main.startColor = kind == 3 ? new Color(.76f, .57f, .32f, .14f)
            : kind == 2 ? new Color(.15f, .12f, .1f, .85f) : new Color(.8f, .93f, 1, .25f);
        main.startRotation3D = true;
        main.startRotationX = Mathf.PI / 2;
        var emission = system.emission;
        emission.rateOverTime = kind == 2 ? 0 : kind == 3 ? 8 : 5;
        if (kind == 2)
            emission.SetBursts(new[] { new ParticleSystem.Burst(0, (short)5) });
        main.duration = kind == 2 ? 18 : 5;
        var shape = system.shape;
        shape.enabled = kind != 1;
        shape.shapeType = ParticleSystemShapeType.Box;
        shape.scale = kind == 3 ? new Vector3(.5f, .25f, 4)
            : kind == 2 ? new Vector3(1, .15f, 1) : new Vector3(3, .01f, 3);
        var velocity = system.velocityOverLifetime;
        velocity.enabled = kind != 1;
        velocity.space = ParticleSystemSimulationSpace.Local;
        velocity.x = kind == 3 ? .5f : kind == 2 ? .7f : .03f;
        var color = system.colorOverLifetime;
        color.enabled = true;
        var gradient = new Gradient();
        gradient.SetKeys(new[] { new GradientColorKey(Color.white, 0), new GradientColorKey(Color.white, 1) },
            new[] { new GradientAlphaKey(0, 0), new GradientAlphaKey(1, .2f),
                new GradientAlphaKey(1, .7f), new GradientAlphaKey(0, 1) });
        color.color = gradient;
        var renderer = go.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = ParticleSystemRenderMode.Billboard;
        renderer.alignment = ParticleSystemRenderSpace.World;
        renderer.sharedMaterial = kind == 2
            ? AssetDatabase.LoadAssetAtPath<Material>("Assets/Resurses/MapParticles/BirdParticle.mat")
            : AssetDatabase.GetBuiltinExtraResource<Material>("Default-Particle.mat");
        if (kind == 2) main.startColor = new Color(1, 1, 1, .85f);
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        if (kind == 1) go.AddComponent<MapParticlePath>();
        if (kind == 3) go.AddComponent<MapParticleInterval>();
        Selection.activeGameObject = go;
        EditorGUIUtility.PingObject(go);
        UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(go.scene);
    }
}

[CustomEditor(typeof(MapParticlePath))]
public sealed class MapParticlePathEditor : UnityEditor.Editor
{
    private void OnSceneGUI()
    {
        serializedObject.Update();
        var points = serializedObject.FindProperty("_points");
        var path = (MapParticlePath)target;
        for (int i = 0; i < points.arraySize; i++)
        {
            var point = points.GetArrayElementAtIndex(i);
            Vector3 world = path.transform.TransformPoint(point.vector3Value);
            Handles.Label(world, $"{i}");
            EditorGUI.BeginChangeCheck();
            Vector3 moved = Handles.PositionHandle(world, path.transform.rotation);
            if (EditorGUI.EndChangeCheck())
                point.vector3Value = path.transform.InverseTransformPoint(moved);
        }
        serializedObject.ApplyModifiedProperties();
    }
}
