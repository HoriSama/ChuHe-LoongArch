using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
public static class Make {
  public static void Build() {
    var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene);
    new GameObject("River").AddComponent<River>();
    EditorSceneManager.SaveScene(scene, "Assets/River.unity");
    var report = BuildPipeline.BuildPlayer(
        new[] { "Assets/River.unity" }, "../build/Sim/River.exe",
        BuildTarget.StandaloneWindows64, BuildOptions.None);
    if (report.summary.result !=
        UnityEditor.Build.Reporting.BuildResult.Succeeded)
      throw new System.Exception("build failed");
  }
}
