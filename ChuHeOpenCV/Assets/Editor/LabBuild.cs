using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;
using UnityEditor.Build.Reporting;
using ChuHe;

[InitializeOnLoad]
public static class LabBuild
{
    const string SceneFile="Assets/Scenes/ChuHe.unity";
    const string Folder="Assets/Generated";
    static LabBuild(){
        if(Application.isBatchMode)return;
        EditorApplication.delayCall+=OpenIfEmpty;
        EditorSceneManager.sceneOpened+=(s,m)=>{if(s.path==SceneFile)EditorApplication.delayCall+=IfNeeded;};
    }
    static void OpenIfEmpty(){
        if(EditorApplication.isPlayingOrWillChangePlaymode)return;
        var s=SceneManager.GetActiveScene();
        if(string.IsNullOrEmpty(s.path)&&!s.isDirty&&SceneManager.sceneCount==1&&File.Exists(SceneFile))
            EditorSceneManager.OpenScene(SceneFile);
        IfNeeded();
    }
    static Lab Current(){
        Scene s=SceneManager.GetActiveScene();
        if(s.path!=SceneFile||!s.isLoaded)return null;
        foreach(var g in s.GetRootGameObjects())if(g.GetComponent<Lab>())return g.GetComponent<Lab>();
        return null;
    }
    static void IfNeeded(){
        if(EditorApplication.isPlayingOrWillChangePlaymode||EditorApplication.isCompiling)return;
        var lab=Current();
        if(lab!=null&&!lab.transform.Find("Model")&&!lab.gameObject.scene.isDirty)Bake(lab);
    }
    [MenuItem("ChuHe/Open lab")]
    public static void Open(){
        if(!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())return;
        EditorSceneManager.OpenScene(SceneFile);IfNeeded();
    }
    [MenuItem("ChuHe/Rebuild model from Inspector")]
    static void Rebuild(){
        var lab=Current();
        if(!lab||Application.isPlaying){Debug.LogWarning("Open Assets/Scenes/ChuHe.unity in Edit mode first.");return;}
        if(EditorUtility.DisplayDialog("楚河寻宝","用当前参数重新生成 Model 层级和对应网格，覆盖该层级的手工修改。","重新生成","取消"))Bake(lab);
    }
    // Explicit batch entry for releases with changed mesh topology.
    public static void BakeAndBuild(){
        EditorSceneManager.OpenScene(SceneFile);
        Bake(Current());
        Build();
    }
    static void Bake(Lab lab){
        var model=new World(new Trial(lab.setup));
        if(!AssetDatabase.IsValidFolder(Folder))AssetDatabase.CreateFolder("Assets","Generated");
        var old=lab.transform.Find("Model");if(old)UnityEngine.Object.DestroyImmediate(old.gameObject);
        var tr=Lab.Item(lab.transform,"Model");
        Dictionary<string,Material> mats=new Dictionary<string,Material>();int n=0;
        foreach(var p in model.parts){
            if(!mats.TryGetValue(p.texture,out Material mat)){
                string path=Folder+"/M_"+(p.texture.Length==0?"Paint":p.texture)+".mat";
                mat=AssetDatabase.LoadAssetAtPath<Material>(path);
                if(!mat){mat=Lab.MakeMat(p.texture);AssetDatabase.CreateAsset(mat,path);}
                mats.Add(p.texture,mat);
            }
            string meshPath=Folder+"/Shape_"+(n++).ToString("D3")+".asset";
            var mesh=Lab.MakeMesh(p);
            var prev=AssetDatabase.LoadAssetAtPath<Mesh>(meshPath);
            if(prev){EditorUtility.CopySerialized(mesh,prev);UnityEngine.Object.DestroyImmediate(mesh);mesh=prev;}
            else AssetDatabase.CreateAsset(mesh,meshPath);
            Lab.AddPart(tr,p,mesh,mat);
        }
        lab.bakedSettings=JsonUtility.ToJson(lab.setup);
        EditorUtility.SetDirty(lab);
        AssetDatabase.SaveAssets();
        EditorSceneManager.MarkSceneDirty(lab.gameObject.scene);
        EditorSceneManager.SaveScene(lab.gameObject.scene);
        if(SceneView.lastActiveSceneView)SceneView.lastActiveSceneView.LookAt(new Vector3(0,.03f,0),Quaternion.Euler(58,-22,0),1.95f);
        Debug.Log("ChuHe | "+n+" mesh objects. Press Play.");
    }
    [MenuItem("ChuHe/Build Windows x64")]
    public static void Build(){
        if(!Application.isBatchMode&&!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())return;
        EditorSceneManager.OpenScene(SceneFile);IfNeeded();
        PlayerSettings.productName="ChuHe Lab";PlayerSettings.companyName="ChuHe";
        PlayerSettings.fullScreenMode=FullScreenMode.Windowed;PlayerSettings.resizableWindow=true;
        PlayerSettings.defaultScreenWidth=1280;PlayerSettings.defaultScreenHeight=800;
        PlayerSettings.colorSpace=ColorSpace.Gamma;
        var opt=new BuildPlayerOptions{scenes=new[]{SceneFile},target=BuildTarget.StandaloneWindows64,locationPathName="Build/ChuHe.exe"};
        var result=BuildPipeline.BuildPlayer(opt);
        if(result.summary.result!=BuildResult.Succeeded)throw new Exception("Windows build failed: "+result.summary.result);
    }
}
