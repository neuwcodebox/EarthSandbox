using System.Collections;
using UnityEngine;
using static UnityEngine.Mathf;

namespace EarthSandbox
{
    internal sealed partial class PlayerCheck
    {
        void HeatReport(int age)
        {
            var w=game.World;
            int warm=0,orange=0,liquid=0,red=0,nonWood=0;
            float bedMax=0,woodMax=0,solidMax=0;
            foreach (int i in w.Thermal.Marks)
            {
                var c=w.Thermal.Field(i);
                float k=c.Heat.Temperature;
                bedMax=Max(bedMax,k);
                if (k>=780) warm++;
                if (k>=1100) orange++;
                if (c.Liquid>.001f) liquid++;
            }
            foreach (var p in w.Thermal.Heated)
            {
                if (p.Removed) continue;
                if (p.Wood) woodMax=Max(woodMax,p.Temperature);
                else solidMax=Max(solidMax,p.Temperature);
                if (p.Temperature<780) continue;
                red++;
                if (!p.Wood) nonWood++;
            }
            Note($"thermal age={age} groundMax={bedMax:F1} above780={warm} above1100={orange} pools={liquid} woodMax={woodMax:F1} solidMax={solidMax:F1} red={red} inorganic={nonWood}");
        }

        IEnumerator Until(long tick,int batch=6)
        {
            while (game.World.Tick<tick)
            {
                for (int i=0;i<batch && game.World.Tick<tick;i++) game.AdvanceOne();
                yield return null;
            }
        }

        IEnumerator HeatFrames(string scenario)
        {
            var w=game.World;
            game.Clock.Pause(true);
            yield return Until(180);
            bool metal=scenario=="roof", wood=scenario=="bark";
            Piece target=wood ? w.Forest.Focal : w.Pieces.Headstone;
            if (metal)
            {
                target=null;
                foreach (var p in w.Pieces.All)
                    if (p.Finish==Finishing.Seam && p.Attached &&
                        (target==null || p.Position.y>target.Position.y)) target=p;
            }
            if (target==null) { Require(false,"No test piece"); yield break; }
            float size=wood ? 2.2f : Max(1,Max(target.Size.x,Max(target.Size.y,target.Size.z)));
            var dir=wood ? new Vector3(.5f,-.08f,-1) : metal ? new Vector3(.72f,1,-.65f) : w.Basin.Lake-target.Position;
            if (!wood && !metal) dir.y=.54f*dir.magnitude;
            var aim=target.Position;
            if (wood) aim-=target.Node.up*target.Size.y*.32f;
            Vector3 eye=aim+dir.normalized*size*1.66f;
            eye.y=Max(eye.y,w.Basin.Sample(eye).Level+1);
            var point=target.Collider.ClosestPoint(eye);
            game.Eye.SetView(eye,Vector3.Lerp(aim,point,wood ? .78f : .32f),54);
            yield return Shot("Initial");
            long start=w.Tick;
            const int cooling=127;
            float hottest=target.Temperature;
            Require(w.Actions.Submit(new Intervention(Tool.Heat,point,1.25f,3.6f)
                { Duration=cooling/60f,Target=target.Id }),"Heating");
            foreach (int age in new[]{30,55,76,96,113,cooling,151,184,231,300})
            {
                yield return Until(start+age);
                hottest=Max(hottest,target.Temperature);
                Note($"probe age={age} kind={target.Kind} id={target.Id} k={target.Temperature:F2} size={target.Size:F3} removed={target.Removed} char={target.Char:F3}");
                HeatReport(age);
                yield return Shot($"Heat{age:0000}");
                if (age==cooling && !target.Removed)
                    Require(w.Actions.Submit(new Intervention(Tool.Cool,target.Position,1.45f,3.6f)
                        { Target=target.Id,Duration=2.44f }),"Cooling");
            }
            Require(hottest>800 && (target.Removed || target.Temperature<hottest-200),"Thermal range");
        }
    }
}
