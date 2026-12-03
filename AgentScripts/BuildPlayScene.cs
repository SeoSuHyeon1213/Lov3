using System.Linq;
using Rhythm.Controls;
using Rhythm.Gameplay;
using Rhythm.Timing;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// 플레이 화면 씬을 만든다. 다시 실행하면 같은 구성으로 덮어쓴다.
public static class BuildPlayScene
{
    const string ScenePath = "Assets/_Project/Scenes/Play.unity";

    public static string All()
    {
        var active = SceneManager.GetActiveScene();
        if (active.isDirty)
            return $"ABORT: 현재 씬 '{active.path}'에 저장 안 된 변경이 있어 새 씬을 만들지 않았습니다.";

        // 가로 화면 전용
        PlayerSettings.defaultInterfaceOrientation = UIOrientation.AutoRotation;
        PlayerSettings.allowedAutorotateToPortrait = false;
        PlayerSettings.allowedAutorotateToPortraitUpsideDown = false;
        PlayerSettings.allowedAutorotateToLandscapeLeft = true;
        PlayerSettings.allowedAutorotateToLandscapeRight = true;

        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        // 16:9 모드에서 남는 여백을 검게 칠하는 뒤 카메라
        var bgGo = new GameObject("Letterbox Camera");
        var bg = bgGo.AddComponent<Camera>();
        bg.clearFlags = CameraClearFlags.SolidColor;
        bg.backgroundColor = Color.black;
        bg.cullingMask = 0;
        bg.depth = -10;
        bg.orthographic = true;

        var camGo = new GameObject("Main Camera") { tag = "MainCamera" };
        camGo.transform.position = new Vector3(0, 0, -10);
        var cam = camGo.AddComponent<Camera>();
        cam.orthographic = true;
        cam.orthographicSize = PlayfieldLayout.OrthoSize;
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0.08f, 0.07f, 0.11f);
        cam.nearClipPlane = 0.1f;
        cam.farClipPlane = 50f;
        cam.depth = 0;
        camGo.AddComponent<AudioListener>();

        var root = new GameObject("Play");
        var source = root.AddComponent<AudioSource>();
        source.playOnAwake = false;
        var clock = root.AddComponent<SongClock>();
        var input = root.AddComponent<PressInput>();
        var play = root.AddComponent<PlayController>();

        var clockSo = new SerializedObject(clock);
        clockSo.FindProperty("music").objectReferenceValue = source;
        clockSo.ApplyModifiedPropertiesWithoutUndo();

        var playSo = new SerializedObject(play);
        playSo.FindProperty("clock").objectReferenceValue = clock;
        playSo.FindProperty("input").objectReferenceValue = input;
        playSo.FindProperty("cam").objectReferenceValue = cam;
        playSo.ApplyModifiedPropertiesWithoutUndo();

        EditorSceneManager.SaveScene(scene, ScenePath);

        var scenes = EditorBuildSettings.scenes.Where(s => s.path != ScenePath).ToList();
        scenes.Insert(0, new EditorBuildSettingsScene(ScenePath, true));
        EditorBuildSettings.scenes = scenes.ToArray();
        AssetDatabase.SaveAssets();

        return $"Scene saved: {ScenePath} (build index 0); build scenes = {string.Join(", ", EditorBuildSettings.scenes.Select(s => s.path))}";
    }
}
