using System.IO;
using UnityEditor;
using UnityEngine;
using static UnityEngine.Mathf;

// Run via script_run in the editor. Inputs are Poly Haven Pine Tree 01 2K twig maps (CC0).
// Stamp individual shoots onto tapered lateral branches for the close and distant levels of detail.
public static class BakeNeedles
{
    const int N = 1024, Atlas = 2*N;
    static Color32[] leaf, opacity, pixels;
    static System.Random random;
    static int ox, oy;
    static float R(float a,float b) => Lerp(a,b,(float)random.NextDouble());

    static Color32[] Read(string map)
    {
        var texture = new Texture2D(2,2);
        texture.LoadImage(File.ReadAllBytes("Artifacts/PolyHaven/pine_tree_01_twig_"+map+".jpg"));
        var result = texture.GetPixels32();
        Object.DestroyImmediate(texture);
        return result;
    }

    static void Put(int x, int y, Color32 c)
    {
        if (x < 6 || x >= N-6 || y < 2 || y >= N-6 || c.a < 12) return;
        int index = ox + x + (oy+y)*Atlas;
        var p = pixels[index];
        float w = c.a/255f;
        float a = w + (1-w)*p.a/255f;
        float t = w/a;
        pixels[index] = new Color32((byte)Lerp(p.r,c.r,t), (byte)Lerp(p.g,c.g,t), (byte)Lerp(p.b,c.b,t),(byte)(255*a));
    }

    static void Stem(Vector2 start, Vector2 end, float width)
    {
        int length = CeilToInt((end-start).magnitude);
        for (int i=0;i<=length;i++)
        {
            float t = i/(float)length;
            Vector2 p = Vector2.Lerp(start,end,t);
            float r = width*(1-.76f*t);
            int range = CeilToInt(r);
            for (int x=-range;x<=range;x++)
            for (int y=-range;y<=range;y++)
            {
                if (x*x+y*y > r*r) continue;
                float shade = R(.78f,1.15f)*(1-.18f*x/r);
                Put(RoundToInt(p.x+x),RoundToInt(p.y+y),
                    new Color32((byte)(95*shade),(byte)(76*shade),(byte)(55*shade),255));
            }
        }
    }

    static void Shoot(Vector2 basePoint, float angle, float size, float brightness)
    {
        Vector2 dir = new Vector2(Sin(angle),Cos(angle)), right = new Vector2(dir.y,-dir.x);
        Vector2 c = basePoint + dir*size*.5f;
        int a = CeilToInt(size*.57f);
        float width = size*R(.44f,.62f);
        for (int j=-a;j<=a;j++)
        for (int i=-a;i<=a;i++)
        {
            float v = .5f + (dir.x*i+dir.y*j)/size;
            float u = .5f + (right.x*i+right.y*j)/width;
            if (u < 0 || v < 0 || u >= 1 || v >= 1) continue;
            int sx = (int)((13+94*u)*Atlas/480);
            int sy = (int)((267+196*v)*Atlas/480);
            int k = sx+sy*Atlas;
            var s = leaf[k];
            byte alpha = opacity[k].r;
            if (alpha < 6) continue;
            Put(RoundToInt(c.x)+i,RoundToInt(c.y)+j, new Color32(
                (byte)Min(255,s.r*brightness), (byte)Min(255,s.g*brightness*1.18f),
                (byte)Min(255,s.b*brightness*1.17f),alpha));
        }
    }

    static void Branch(int index)
    {
        float warp = R(-27,27);
        Vector2 Axis(float t) => new Vector2(N*.5f + warp*Sin(4*t)+4*Sin(21*t),3+t*909);
        for (int j=0;j<20;j++) Stem(Axis(j*.05f),Axis((j+1)*.05f),13-.45f*j);
        int pairs = index==2 ? 11 : 16;
        for (int j=0;j<pairs;j++)
        for (int side=-1;side<=1;side+=2)
        {
            if (j>2 && R(0,1)<.12f) continue;
            float t = .08f + (j+R(0,.8f))/pairs*.87f;
            float angle = side*(R(1.12f,1.58f)-.65f*t);
            float len = (1.12f-t)*R(215,390)+39;
            Vector2 root = Axis(t);
            Vector2 end = root + len * new Vector2(Sin(angle),Cos(angle));
            Stem(root,end,5.1f-2*t);
            float light = R(.75f,1.06f);
            int count = CeilToInt(len/(index==2 ? 26 : 16));
            for (int k=0;k<count;k++)
            {
                float s = (k+R(.01f,.99f))/count;
                Vector2 p = Vector2.Lerp(root,end,s);
                int sign = (k%2==0) ? -1 : 1;
                float a = angle + R(.43f,1.13f)*sign;
                Shoot(p,a,R(64,131)*(1.17f-.43f*s),light*R(.66f,1.06f)*(.89f+.23f*s));
            }
            Shoot(end,angle-side*.24f,R(72,106),light*1.14f);
        }
        for (int j=0;j<43;j++)
        {
            float t = .21f+.79f*j/43;
            Shoot(Axis(t),R(-1.27f,1.27f),R(84,130),R(.86f,1.21f));
        }
        Shoot(Axis(1),0,98,1.23f);
    }

    public static string Run()
    {
        random = new System.Random(31703);
        leaf = Read("diff");
        opacity = Read("alpha");
        pixels = new Color32[Atlas*Atlas];
        for (int k=0;k<4;k++)
        {
            ox = (k&1)*N;
            oy = (k>>1)*N;
            Branch(k);
        }
        const string dst = "Assets/EarthSandbox/Resources/Surface/Pine.png";
        var sheet = new Texture2D(Atlas,Atlas,TextureFormat.RGBA32,false);
        sheet.SetPixels32(pixels);
        sheet.Apply();
        File.WriteAllBytes(dst, sheet.EncodeToPNG());
        Object.DestroyImmediate(sheet);
        pixels = leaf = opacity = null;
        AssetDatabase.ImportAsset(dst, ImportAssetOptions.ForceSynchronousImport);
        var importer = (TextureImporter)AssetImporter.GetAtPath(dst);
        importer.textureType = TextureImporterType.Default;
        importer.sRGBTexture = true;
        importer.alphaIsTransparency = true;
        importer.mipmapEnabled = true;
        importer.mipMapsPreserveCoverage = true;
        importer.alphaTestReferenceValue = .35f;
        importer.filterMode = FilterMode.Trilinear;
        importer.wrapMode = TextureWrapMode.Clamp;
        importer.anisoLevel = 4;
        importer.maxTextureSize = 2048;
        importer.textureCompression = TextureImporterCompression.CompressedHQ;
        importer.SaveAndReimport();
        return dst;
    }
}
