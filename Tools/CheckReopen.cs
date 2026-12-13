using System;
using System.IO;
using System.Linq;
using System.Text;
using EarthSandbox;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

// The test harness installs this and BakeType.cs in an isolated copy.
// Only inspect assets. Do not enter Play mode or save the opened scene.
public static class CheckReopen
{
    static void Require(bool ok,string message)
    {
        if (!ok) throw new InvalidDataException(message);
    }

    public static void Run()
    {
        const string path="Assets/Scenes/EarthSandbox.unity";
        var report=new StringBuilder();
        report.AppendLine($"Unity {Application.unityVersion}, {SystemInfo.graphicsDeviceName}");
        Require(EditorBuildSettings.scenes.First(s=>s.enabled).path==path,"startup scene");
        var scene=EditorSceneManager.OpenScene(path);
        var components=scene.GetRootGameObjects().SelectMany(x=>x.GetComponentsInChildren<Component>(true)).ToArray();
        Require(components.All(c=>c),"Missing component after import");
        var game=components.OfType<SandboxGame>().Single();
        Require(game.enabled && game.GetComponent<Camera>() && game.GetComponent<HDAdditionalCameraData>(),"Camera");
        Require(components.OfType<Light>().Any(l=>l.enabled),"Sun");
        Require(components.OfType<Volume>().Single().sharedProfile,"Volume");
        var pipeline=GraphicsSettings.currentRenderPipeline;
        Require(pipeline is HDRenderPipelineAsset,"HDRP");
        report.AppendLine($"{scene.path} roots {scene.rootCount} components {components.Length} pipeline {pipeline.name}");
        int assets=0;
        foreach (string file in AssetDatabase.GetAllAssetPaths())
        {
            if (!file.StartsWith("Assets/EarthSandbox/",StringComparison.Ordinal) || AssetDatabase.IsValidFolder(file))
                continue;
            Require(AssetDatabase.LoadMainAssetAtPath(file),file);
            assets++;
        }
        var shaders=Resources.LoadAll<Shader>("Shaders").Where(s=>
            AssetDatabase.GetAssetPath(s).StartsWith("Assets/EarthSandbox/",StringComparison.Ordinal)).ToArray();
        int expected=Directory.GetFiles("Assets/EarthSandbox/Resources/Shaders","*.shader").Length;
        Require(expected>0 && expected==shaders.Length,"shader count");
        foreach (var shader in shaders)
            Require(shader.isSupported && !ShaderUtil.ShaderHasError(shader),shader.name);
        var stand=Resources.Load<Material>("Surface/Stand");
        Require(stand && stand.shader && stand.enableInstancing,"foliage");
        foreach (var key in new[]{"Meadow","Strata","Moss","Scree","Granite","Timber","Bark","Litter"})
            Require(Resources.Load<Texture2D>("Surface/"+key) && Resources.Load<Texture2D>("Surface/"+key+"Normal"),key);
        var atlas=Resources.Load<Texture2D>("Surface/Pine");
        Require(atlas,"Pine");
        var samples=new Samples();
        var sounds=(Sound[])Enum.GetValues(typeof(Sound));
        foreach (var sound in sounds) Require(samples[sound].Length>0,sound.ToString());
        report.AppendLine($"assets {assets}, shaders {shaders.Length}, pine {atlas.width}x{atlas.height}, sounds {sounds.Length}");
        report.Append(BakeType.Check());
        using (var basin=new Basin(WorldOptions.Default))
        {
            Require(double.IsFinite(basin.Water.Volume()) && basin.Water.Volume()>0,"Initial water");
            report.AppendLine($"lake {basin.Lake:F3}, water {basin.Water.Volume():F4}");
        }
        File.WriteAllText("Reopen.txt",report.ToString());
        Debug.Log(report.ToString());
    }
}
