using System;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// Создаёт в TabletopCameraStudy кнопку закрытия руки в городе и назначает её HandManager.
/// Повторный запуск только обновляет оформление существующей кнопки.
/// </summary>
public static class HandCloseButtonSetup
{
    private const string SpritePath = "Assets/Resurses/closebutton.png";
    private const string ButtonName = "CloseButton";
    private static readonly Vector2 ButtonSize = new Vector2(48, 45);

    [MenuItem("Tools/UI/Кнопка закрытия руки")]
    public static void Apply()
    {
        Require(!EditorApplication.isPlayingOrWillChangePlaymode, "Обновляйте сцену вне Play Mode.");
        var scene = SceneManager.GetSceneByPath(TabletopCameraStudySetup.ScenePath);
        bool openedHere = !scene.IsValid() || !scene.isLoaded;
        if (openedHere) scene = EditorSceneManager.OpenScene(TabletopCameraStudySetup.ScenePath, OpenSceneMode.Additive);
        Require(!scene.isDirty, "Сначала сохраните изменения настольной сцены.");

        var hand = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<HandManager>(true)).Single();
        var serialized = new SerializedObject(hand);
        var panel = serialized.FindProperty("handTransform").objectReferenceValue as RectTransform;
        Require(panel != null, "У HandManager не назначена панель руки (handTransform).");
        var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(SpritePath);
        Require(sprite != null, "Не найден спрайт кнопки закрытия: " + SpritePath);

        var rect = panel.Find(ButtonName) as RectTransform;
        if (rect == null)
        {
            rect = new GameObject(ButtonName, typeof(RectTransform)).GetComponent<RectTransform>();
            rect.SetParent(panel, false);
        }
        var go = rect.gameObject;
        go.layer = panel.gameObject.layer;
        // Правый верхний угол панели: карты выровнены по центру и сюда не заходят.
        rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.one;
        rect.anchoredPosition = new Vector2(-8, -8);
        rect.sizeDelta = ButtonSize;
        rect.localScale = Vector3.one;

        var image = Ensure<Image>(go);
        image.sprite = sprite;
        image.type = Image.Type.Simple;
        image.preserveAspect = true;
        image.color = Color.white;
        image.raycastTarget = true;
        var button = Ensure<Button>(go);
        button.targetGraphic = image;
        Ensure<LayoutElement>(go).ignoreLayout = true;
        Ensure<UIButtonSound>(go);
        // Видимость задаёт HandManager.RefreshUI: только открытая рука в городе.
        go.SetActive(false);

        serialized.FindProperty("cityCloseButton").objectReferenceValue = button;
        serialized.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(go);
        EditorSceneManager.MarkSceneDirty(scene);
        Require(EditorSceneManager.SaveScene(scene), "Не удалось сохранить настольную сцену.");
        if (openedHere && SceneManager.sceneCount > 1) EditorSceneManager.CloseScene(scene, true);
        Debug.Log("HAND_CLOSE_BUTTON_READY: кнопка закрытия руки создана и назначена HandManager.");
    }

    private static T Ensure<T>(GameObject go) where T : Component =>
        go.TryGetComponent<T>(out var value) ? value : go.AddComponent<T>();

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
