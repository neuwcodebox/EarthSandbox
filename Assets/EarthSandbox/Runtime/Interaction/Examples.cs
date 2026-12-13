using UnityEngine;

namespace EarthSandbox
{
    public enum Example { Rockfall, Immersion, Pier, Storm, Flood, Wildfire, Quake, Entry, Blast }

    public static class Examples
    {
        public static readonly string[] Names={"절벽의 낙석","돌과 통나무","부두 지지 상실","숲을 지나는 비","강을 막는 둑","바람을 타는 불","호수 바닥의 지진","대기 진입","수면 위 폭발"};
        public static readonly string[] Commands={"암괴 아래를 깎습니다","같은 높이에서 놓습니다","한쪽 기둥 밑을 팝니다",
            "강수와 돌풍을 함께 줍니다","유출구 아래에 흙을 쌓습니다","숲 가장자리에 열과 바람을 줍니다","호수 밑을 어긋나게 해 파동을 일으킵니다","100 km 상공에서 호수 방향으로 진입합니다",
            "빛 구슬을 떨어뜨려 물결과 수증기를 관찰합니다"};

        public static void Begin(SandboxGame game,Example example)
        {
            var w=game.World;
            var b=w.Basin;
            var input=w.Actions;
            game.Input.Select(Tool.Inspect);
            game.Input.Deselect();
            switch (example)
            {
                case Example.Rockfall:
                    game.Eye.Visit(w,Lookout.Cliff);
                    var block=w.Pieces.Headstone;
                    var basePoint=block.Origin-Vector3.up*block.Size.y*.5f;
                    input.Submit(new Intervention(Tool.Dig,basePoint+Vector3.right*(block.Size.x*.206f),
                        block.Size.x*.468f,block.Size.y*.724f));
                    break;
                case Example.Immersion:
                    game.Eye.SetView(b.Lake+new Vector3(-2,2,-9),b.Lake+new Vector3(0,1.52f,0),49);
                    input.Submit(new Intervention(Tool.Stone,b.Lake+new Vector3(-2,5.6f,0),.8f)
                        { Rotation=Quaternion.Euler(0,29,0) });
                    input.Submit(new Intervention(Tool.Log,b.Lake+new Vector3(2,5.6f,0),1.64f)
                        { Rotation=Quaternion.Euler(14,39,74) });
                    break;
                case Example.Pier:
                    var pivot=b.Pier+new Vector3(16,3,-12);
                    game.Eye.SetView(pivot,w.Pieces.PierEnd.Origin-Vector3.right*5);
                    int k=0;
                    foreach (var member in w.Pieces.All)
                    {
                        if (member.Kind!=PieceKind.Post || k++!=6) continue;
                        input.Submit(new Intervention(Tool.Dig,member.Origin,1.51f,3));
                        break;
                    }
                    break;
                case Example.Storm:
                    game.Eye.Visit(w,Lookout.Pier);
                    input.Submit(new Intervention(Tool.Rain,b.Lake,134,1) { Duration=22 });
                    input.Submit(new Intervention(Tool.Wind,b.Lake,123,24)
                        { Duration=16,Direction=new Vector3(-.88f,0,.48f) });
                    break;
                case Example.Wildfire:
                    var tree=w.Forest.Focal;
                    if (tree!=null && tree.Removed) tree=null;
                    var at=tree!=null ? tree.Position-tree.Node.up*(tree.Size.y*.5f-.62f) : b.Grove;
                    game.Eye.AtFire(w,at,tree);
                    input.Submit(new Intervention(Tool.Wind,at,70,7)
                        { Direction=new Vector3(1,0,.34f),Duration=24 });
                    input.Submit(new Intervention(Tool.Heat,at,1.66f,1.39f)
                        { Target=tree?.Id??-1,Duration=3.2f });
                    break;
                case Example.Quake:
                    game.Eye.SetView(b.Lake+new Vector3(-19,2,-9),b.Lake+new Vector3(2,.2f,1),49);
                    var ground=b.Lake;
                    ground.y=b.Height(ground.x,ground.z);
                    if (w.Gauges[0]==null)
                    {
                        w.Gauges.Place(w,ground+Vector3.right*22,Vector3.right);
                        w.Gauges.Place(w,ground+Vector3.right*74,Vector3.right);
                        w.Gauges.Select(0);
                    }
                    input.Submit(new Intervention(Tool.Quake,ground,16,1.34f) { Direction=Vector3.right,Duration=.61f });
                    break;
                case Example.Blast:
                    game.Eye.SetView(b.Lake+new Vector3(38,43,-83),b.Lake+Vector3.up*15,67);
                    input.Submit(new Intervention(Tool.Blast,b.Lake,64,2));
                    break;
                case Example.Entry:
                    game.Eye.SetView(b.Lake+new Vector3(26,4,-25),b.Lake+new Vector3(-24,33,11),77);
                    input.Submit(new Intervention(Tool.Entry,b.Lake,2,13)
                        { Direction=Flight.Direction(new Vector3(1,0,-.25f),53) });
                    break;
                case Example.Flood:
                    game.Eye.Visit(w,Lookout.Outlet);
                    var p=b.Outlet;
                    var tangent=new Vector3(b.Shape.Channel(p.z+2)-b.Shape.Channel(p.z-2),0,4).normalized;
                    var lateral=Vector3.Cross(tangent,Vector3.up);
                    input.Submit(new Intervention(Tool.Raise,p-lateral*14,2.3f,3.8f) { Path=new [] {p+lateral*14} });
                    input.Submit(new Intervention(Tool.Pour,p+tangent*7,3,48) { Duration=13 });
                    break;
            }
        }
    }
}
