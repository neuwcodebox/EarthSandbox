using System.Text;
using System.Threading.Tasks;
using EarthSandbox;
using UnityEngine;

public static class CheckSupports
{
    // Run in Play Mode. Check the lower hull against the same triangle surface that an edit will replace.
    public static async Task<string> Run()
    {
        var game = Object.FindAnyObjectByType<SandboxGame>();
        var original = game.Options;
        var output = new StringBuilder();
        foreach (var seed in new[] {1729,4283,0,-1,6021})
        {
            var options = original;
            options.Seed = seed;
            game.Generate(options);
            game.Clock.Pause(true);
            await Task.Yield();
            var w = game.World;
            var b = w.Basin;
            int misses = 0, rocks = 0, posts = 0, trees = 0, buried = 0;
            float maxGap = 0;
            foreach (var part in w.Pieces.All)
            {
                if (part.Support == Fixing.Supported || part.Support == Fixing.Free) continue;
                if (part.Kind == PieceKind.Tree)
                {
                    Vector3 root = part.Position - part.Rotation*Vector3.up*part.Size.y*.5f;
                    if (root.y > b.Height(root.x,root.z)) misses++;
                    trees++;
                    continue;
                }
                if (part.Kind == PieceKind.Post) posts++;
                if (part.Kind == PieceKind.Rock) rocks++;
                float gap = float.PositiveInfinity, highest = float.NegativeInfinity;
                foreach (var v in part.Shape.Hull)
                {
                    var p = part.Node.TransformPoint(v);
                    float clearance = p.y - b.Height(p.x,p.z);
                    gap = Mathf.Min(gap,clearance);
                    highest = Mathf.Max(highest,clearance);
                }
                if (gap > .015f)
                {
                    if (misses<4) output.Append($" {part.Kind} #{part.Id} {gap:F3}m");
                    misses++;
                    maxGap = Mathf.Max(maxGap,gap);
                }
                if (highest < -.05f) buried++;
            }
            Vector3 anchor = w.Pieces.Headstone.Position;
            int initial = w.Pieces.Count;
            game.Eye.Visit(w,Lookout.Below);
            await Task.Yield();
            bool below = game.View.Submerged;
            game.Eye.Visit(w,Lookout.Pier);
            for (int j=0;j<60;++j) game.Clock.SingleStep(w.Step);
            int moves = 0;
            foreach (var part in w.Pieces.All)
                if (part.Removed || Vector3.Distance(part.Position,part.Origin)>.04f) moves++;
            output.AppendLine($" seed={seed} rocks={rocks} posts={posts} trees={trees} gapCount={misses} max={maxGap:F4} buried={buried} below={below} moves={moves} new={w.Pieces.Count-initial} headstone={anchor}");
            await Task.Yield();
        }
        game.Generate(original);
        return output.ToString();
    }
}
