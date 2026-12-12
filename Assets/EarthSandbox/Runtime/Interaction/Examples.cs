using UnityEngine;

namespace EarthSandbox
{
    public enum Example { Rockfall, Immersion, Pier, Storm, Flood }

    public static class Examples
    {
        public static readonly string[] Names={"절벽의 낙석","돌과 통나무","부두 지지 상실","숲을 지나는 비","강을 막는 둑"};
        public static readonly string[] Commands={"암괴 아래를 깎습니다","같은 높이에서 놓습니다","한쪽 기둥 밑을 팝니다",
            "강수와 돌풍을 함께 줍니다","유출구 아래에 흙을 쌓습니다"};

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
                        block.Size.x*.468f,block.Size.y*.644f));
                    break;
                case Example.Immersion:
                    game.Eye.SetView(b.Lake+new Vector3(-5,2.4f,-12),b.Lake+new Vector3(0,1.43f,0),61);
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
