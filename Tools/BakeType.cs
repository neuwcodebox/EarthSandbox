using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;
using Object=UnityEngine.Object;

// Run from the project root outside Play mode, after changing UI copy.
// This edits only the two local interface fonts, not the TMP project defaults.
public static class BakeType
{
    const string Folder="Assets/EarthSandbox/Resources/Type/";
    const int Size=58,Padding=6,Width=2048,Height=1024;
    static readonly string[] Weights={"Medium","Bold"};

    static string Alphabet()
    {
        // TMP looks this up when preparing truncation even when the
        // literal ellipsis does not occur in any label.
        var chars=new SortedSet<char> { '\u2026' };
        for (char c=' ';c<='~';c++) chars.Add(c);
        foreach (string f in Directory.EnumerateFiles("Assets/EarthSandbox/Runtime","*.cs",SearchOption.AllDirectories))
            foreach (char c in File.ReadAllText(f,Encoding.UTF8)) if (c>=128 && !char.IsControl(c)) chars.Add(c);
        var array=new char[chars.Count];
        chars.CopyTo(array);
        return new string(array);
    }

    static Font Source(string weight) => AssetDatabase.LoadAssetAtPath<Font>(Folder+"Pretendard-"+weight+".otf");
    static string Target(string weight) => Folder+"Interface-"+weight+".asset";
    static string Describe(TMP_FontAsset f)
    {
        var info=new SerializedObject(f);
        var clear=info.FindProperty("m_ClearDynamicDataOnBuild");
        return $"{f.name} {f.atlasPopulationMode} scale={f.faceInfo.scale} point={f.faceInfo.pointSize} pad={f.atlasPadding} {f.atlasTextureCount}x{f.atlasWidth}×{f.atlasHeight} glyphs={f.glyphTable.Count} pairs={f.fontFeatureTable.glyphPairAdjustmentRecords.Count} clear={clear?.boolValue}";
    }

    static void RemoveTransient(TMP_FontAsset f)
    {
        foreach (var t in f.atlasTextures) if (t && !EditorUtility.IsPersistent(t)) Object.DestroyImmediate(t);
        if (f.material && !EditorUtility.IsPersistent(f.material)) Object.DestroyImmediate(f.material);
        Object.DestroyImmediate(f);
    }

    public static string Compare()
    {
        var results=new StringBuilder();
        string chars=Alphabet();
        results.AppendLine($"Requested {chars.Length} characters");
        foreach (var weight in Weights)
        for (int a=0;a<2;a++)
        {
            var watch=System.Diagnostics.Stopwatch.StartNew();
            int height=a==0 ? 2048 : Height;
            var f=TMP_FontAsset.CreateFontAsset(Source(weight),Size,Padding,GlyphRenderMode.SDFAA,Width,height,AtlasPopulationMode.Dynamic,false);
            try
            {
                f.TryAddCharacters(chars,out string missing,true);
                results.AppendLine($"{Describe(f)} time={watch.Elapsed.TotalMilliseconds:F1}ms missing={missing}");
            }
            finally { RemoveTransient(f); }
        }
        return results.ToString();
    }

    static void Store(TMP_FontAsset f,string path)
    {
        if (string.IsNullOrEmpty(AssetDatabase.GetAssetPath(f))) AssetDatabase.AddObjectToAsset(f,path);
        f.material.name=f.name+" Material";
        f.atlasTexture.name=f.name+" Atlas";
        if (!EditorUtility.IsPersistent(f.atlasTexture)) AssetDatabase.AddObjectToAsset(f.atlasTexture,path);
        if (!EditorUtility.IsPersistent(f.material)) AssetDatabase.AddObjectToAsset(f.material,path);
        EditorUtility.SetDirty(f.atlasTexture);
        EditorUtility.SetDirty(f.material);
        EditorUtility.SetDirty(f);
    }

    public static string Run()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Leave Play mode first.");
        string chars=Alphabet();
        foreach (var weight in Weights)
        {
            string path=Target(weight);
            var source=Source(weight);
            var f=AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(path);
            if (!f)
            {
                if (File.Exists(path)) throw new InvalidOperationException("Unexpected asset: "+path);
                f=TMP_FontAsset.CreateFontAsset(source,Size,Padding,GlyphRenderMode.SDFAA,Width,Height,AtlasPopulationMode.Dynamic,false);
                f.name="Interface-"+weight;
                if (!f.TryAddCharacters(chars,out string missing,true))
                {
                    RemoveTransient(f);
                    throw new InvalidOperationException("Glyphs do not fit: "+missing);
                }
                f.atlasPopulationMode=AtlasPopulationMode.Static;
                AssetDatabase.CreateAsset(f,path);
                var extra=TMP_FontAsset.CreateFontAsset(source,Size,Padding,GlyphRenderMode.SDFAA,512,512,AtlasPopulationMode.Dynamic,true);
                extra.name="Additional "+weight;
                var info=new SerializedObject(extra);
                var clear=info.FindProperty("m_ClearDynamicDataOnBuild");
                if (clear!=null) clear.boolValue=true;
                info.ApplyModifiedPropertiesWithoutUndo();
                Store(extra,path);
                f.fallbackFontAssetTable=new List<TMP_FontAsset> {extra};
            }
            else
            {
                // Grow in place without breaking the asset GUID or its sub-asset links.
                if (f.name!="Interface-"+weight) throw new InvalidOperationException("Unexpected typeface at "+path);
                if (!f.HasCharacters(chars))
                {
                    f.atlasPopulationMode=AtlasPopulationMode.Dynamic;
                    try
                    {
                        if (!f.TryAddCharacters(chars,out string missing,true))
                            throw new InvalidOperationException("Check coverage and size for: "+missing);
                    }
                    finally { f.atlasPopulationMode=AtlasPopulationMode.Static; }
                }
            }
            var fallback=f.fallbackFontAssetTable[0];
            if (fallback.glyphTable.Count>0)
            {
                fallback.ClearFontAssetData(true);
                Store(fallback,path);
            }
            // TextCore also extracts pair adjustments for glyphs absent
            // from this subset. Keep the pairs this atlas can actually use.
            var glyphs=new HashSet<uint>();
            foreach (var glyph in f.glyphTable) glyphs.Add(glyph.index);
            f.fontFeatureTable.glyphPairAdjustmentRecords.RemoveAll(pair=>
                !glyphs.Contains(pair.firstAdjustmentRecord.glyphIndex) ||
                !glyphs.Contains(pair.secondAdjustmentRecord.glyphIndex));
            Store(f,path);
            AssetDatabase.SaveAssetIfDirty(f);
            AssetDatabase.ImportAsset(path,ImportAssetOptions.ForceUpdate);
        }
        return Check();
    }

    public static string Check()
    {
        var results=new StringBuilder();
        string chars=Alphabet();
        foreach (var weight in Weights)
        {
            var f=AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(Target(weight));
            if (!f || !f.material || !f.atlasTexture || f.atlasPopulationMode!=AtlasPopulationMode.Static ||
                !f.HasCharacters(chars) || f.fallbackFontAssetTable.Count!=1) throw new InvalidDataException(weight);
            var extra=f.fallbackFontAssetTable[0];
            if (extra.atlasPopulationMode!=AtlasPopulationMode.Dynamic || extra.sourceFontFile!=Source(weight))
                throw new InvalidDataException("No dynamic source for "+weight);
            results.AppendLine(Describe(f));
            results.AppendLine(Describe(extra));
        }
        return results.ToString();
    }
}
