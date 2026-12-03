using System.Collections.Generic;
using System.Linq;
using Rhythm.Controls;
using Rhythm.Debugging;
using Rhythm.Timing;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class BuildM0Scene
{
    const string ScenePath = "Assets/_Project/Scenes/M0_ClickTrack.unity";

    public static string All()
    {
        var log = new List<string>();
        log.Add(SetLowLatencyAudio());
        log.Add(CreateScene());
        return string.Join("\n", log);
    }

    static string SetLowLatencyAudio()
    {
        var audioManager = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/AudioManager.asset").FirstOrDefault();
        var so = new SerializedObject(audioManager);
        var p = so.FindProperty("m_RequestedDSPBufferSize"); // Project Settings > Audio > DSP Buffer Size
        int before = p.intValue;
        p.intValue = 256; // Best latency
        so.ApplyModifiedProperties();
        AssetDatabase.SaveAssets();
        return $"DSP buffer: {before} -> {p.intValue}";
    }

    static string CreateScene()
    {
        var active = SceneManager.GetActiveScene();
        if (active.isDirty)
            return $"ABORT: 현재 씬 '{active.path}'에 저장 안 된 변경이 있어 새 씬을 만들지 않았습니다.";

        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        var camGo = new GameObject("Main Camera") { tag = "MainCamera" };
        var cam = camGo.AddComponent<Camera>();
        cam.orthographic = true;
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0.08f, 0.06f, 0.12f);
        camGo.transform.position = new Vector3(0, 0, -10);
        camGo.AddComponent<AudioListener>();

        var root = new GameObject("M0_ClickTrack");
        var source = root.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.loop = false;

        var clock = root.AddComponent<SongClock>();
        var input = root.AddComponent<PressInput>();
        var test = root.AddComponent<ClickTrackTest>();

        var clockSo = new SerializedObject(clock);
        clockSo.FindProperty("music").objectReferenceValue = source;
        clockSo.ApplyModifiedPropertiesWithoutUndo();

        var testSo = new SerializedObject(test);
        testSo.FindProperty("clock").objectReferenceValue = clock;
        testSo.FindProperty("input").objectReferenceValue = input;
        testSo.ApplyModifiedPropertiesWithoutUndo();

        System.IO.Directory.CreateDirectory("Assets/_Project/Scenes");
        EditorSceneManager.SaveScene(scene, ScenePath);

        var scenes = EditorBuildSettings.scenes.Where(s => s.path != ScenePath).ToList();
        scenes.Insert(0, new EditorBuildSettingsScene(ScenePath, true));
        EditorBuildSettings.scenes = scenes.ToArray();

        return $"Scene saved: {ScenePath} (build index 0)";
    }
}
