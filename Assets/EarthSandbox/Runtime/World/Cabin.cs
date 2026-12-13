using UnityEngine;
using static EarthSandbox.PieceKind;
using static EarthSandbox.Finishing;
using static UnityEngine.Mathf;

namespace EarthSandbox
{
    /// <summary>Small timber lodges on independent piers. Each fastening points to a
    /// physical load path through the floor and foundation, in build order.</summary>
    static class Cabin
    {
        public static void Build(Experiment w,Settlement village,Vector3 origin,Quaternion rotation,int lot)
        {
            Vector3 At(Vector3 local) => origin+rotation*local;
            float Ground(Vector3 local)
            {
                Vector3 p=At(local);
                return w.Basin.Height(p.x,p.z)-origin.y;
            }
            Piece Put(PieceKind material,Finishing finish,Vector3 centre,Vector3 size,
                Piece a=null,Piece b=null,float pitch=0,float yaw=0)
            {
                var p=w.Pieces.Add(material,At(centre),size,rotation*Quaternion.Euler(pitch,yaw,0),
                    a==null ? Fixing.Fixed : Fixing.Supported,lot,a?.Id??-1,b?.Id??-1);
                p.Finish=finish;
                w.Pieces.Redraw(p);
                return p;
            }
            const float span=3.34f,depth=2.46f,face=-depth;
            float slope=lot%2==0 ? .136f : -.087f;
            float angle=Atan(slope)*Rad2Deg;
            float Height(float z) => 3.0f-slope*z;
            var posts=new Piece[3,2];
            var floor=new Piece[2];
            var porch=new Piece[2];
            var sills=new Piece[2,2];
            var end=new Piece[2,2];

            for (int k=0;k<2;k++)
            {
                float z=k==0 ? face : depth;
                for (int i=0;i<3;i++)
                {
                    var pos=new Vector3((i-1)*span,0,z);
                    float bottom=Ground(pos)-.35f;
                    var foot=Put(Concrete,Cement,pos+Vector3.up*((bottom-.42f)*.5f),
                        new Vector3(.52f,-.42f-bottom,.55f));
                    if (k==0 && i==2 && lot==0) village.Footing=foot;
                    if (i==0) { posts[i,k]=foot; continue; }
                    sills[i-1,k]=Put(Beam,DarkWood,new Vector3(pos.x-span*.5f,-.29f,z),
                        new Vector3(span-.004f,.26f,.24f),posts[i-1,k],foot);
                    posts[i,k]=foot;
                }
            }

            for (int i=0;i<2;i++)
            {
                float x=(i-.5f)*span;
                floor[i]=Put(Board,Deck,new Vector3(x,-.08f,0),new Vector3(3.33f,.16f,5.2f),sills[i,0],sills[i,1]);
                porch[i]=Put(Board,Deck,new Vector3(x,-.08f,-3.13f),new Vector3(3.33f,.16f,1.05f),sills[i,0]);
                Put(Beam,DarkWood,new Vector3(x,-.28f,-3.54f),new Vector3(3.31f,.235f,.16f),sills[i,0]);
            }
            for (int k=0;k<2;k++)
            {
                float z=k==0 ? face : depth;
                float h=Height(z);
                for (int i=0;i<3;i++)
                {
                    float x=(i-1)*span;
                    var post=Put(Metal,Steel,new Vector3(x,(h-.25f)*.5f,z),
                        new Vector3(.19f,h-.25f,.19f),floor[i==0 ? 0 : 1]);
                    if (k==0 && i==2 && lot==0) village.Column=post;
                    posts[i,k]=post;
                    if (i==0) continue;
                    float mx=x-span*.5f;
                    Piece header=end[i-1,k]=Put(Beam,DarkWood,new Vector3(mx,h-.135f,z),
                        new Vector3(span-.006f,.226f,.183f),posts[i-1,k],post);
                    if (k==1)
                    {
                        Put(Board,Siding,new Vector3(mx,(h-.251f)*.5f,z),
                            new Vector3(span-.2f,h-.251f,.15f),posts[i-1,k],post);
                        continue;
                    }
                    float width=span-.2f;
                    float low=i==1 ? .36f : .058f;
                    Put(Board,Siding,new Vector3(mx,low*.5f,z),new Vector3(width,low,.16f),floor[i-1]);
                    float high=Min(2.41f,h-.29f);
                    Put(Board,Siding,new Vector3(mx,(high+h-.251f)*.5f,z),
                        new Vector3(width,h-.251f-high,.163f),header);
                    int panes=i==1 ? 3 : 2;
                    for (int j=0;j<panes;j++)
                    {
                        float px=mx+width*((j+.5f)/panes-.5f);
                        float wide=width/panes;
                        var frame=Put(Metal,Steel,new Vector3(px-wide*.5f+.028f,(high+low)*.5f,z),
                            new Vector3(.053f,high-low,.135f),header);
                        float inner=wide-.058f;
                        if (i==2 && j==0)
                        {
                            var door=Put(Board,Door,new Vector3(px+.028f,(high+low)*.5f,z),
                                new Vector3(inner,high-low-.018f,.083f),frame);
                            Put(Metal,Steel,new Vector3(px+wide*.34f,1.13f,z-.091f),
                                new Vector3(.04f,.47f,.083f),door);
                            continue;
                        }
                        var glass=Put(Glass,Window,new Vector3(px+.028f,(high+low)*.5f,z),
                            new Vector3(inner,high-low-.013f,.023f),frame,header);
                        if (i==1 && j==1 && lot==0) village.FrontWindow=glass;
                    }
                    Put(Metal,Steel,new Vector3(mx,low+.021f,z-.115f),new Vector3(width,.04f,.085f),floor[i-1]);
                }
            }
            for (int i=0;i<2;i++)
            {
                float x=(2*i-1)*span;
                const int panels=8;
                float width=(depth*2-.2f)/panels;
                var lintel=Put(Beam,DarkWood,new Vector3(x,Height(0)-.134f,0),
                    new Vector3(.191f,.25f,depth*2-.287f),posts[i*2,0],posts[i*2,1],angle);
                Put(Beam,DarkWood,new Vector3(x+(2*i-1)*.112f,Height(0)-.287f,0),
                    new Vector3(.029f,.156f,depth*2+.167f),lintel,pitch:angle);
                // Two bays look across the slope. Keep a real opening and
                // narrow framing, with the sash carried by the sill and header.
                int first=2+(i+lot)%3;
                const int lights=3;
                float low=.95f+.115f*((lot+i)%3);
                float high=2.24f;
                float centre=(first+(lights-panels)*.5f)*width;
                float aperture=lights*width-.006f;
                var lower=Put(Board,Siding,new Vector3(x,(low-.064f)*.5f,centre),
                    new Vector3(aperture,low-.064f,.156f),floor[i],yaw:90);
                var sill=Put(Beam,DarkWood,new Vector3(x,low-.032f,centre),
                    new Vector3(aperture,.063f,.233f),lower,yaw:90);
                var frame=Put(Beam,DarkWood,new Vector3(x,high+.032f,centre),
                    new Vector3(aperture,.063f,.179f),lintel,yaw:90);
                for (int j=0;j<panels;j++)
                {
                    float z=(j-(panels-1)*.5f)*width;
                    float h=Height(z)-.264f-.5f*width*Abs(slope);
                    if (j<first || j>=first+lights)
                    {
                        Put(Board,Siding,new Vector3(x,h*.5f,z),new Vector3(width-.004f,h,.157f),
                            posts[i*2,0],posts[i*2,1],yaw:90);
                        continue;
                    }
                    float top=high+.064f;
                    Put(Board,Siding,new Vector3(x,(top+h)*.5f,z),
                        new Vector3(width-.004f,h-top,.157f),lintel,yaw:90);
                    float mid=(high+low)*.5f;
                    void Mullion(float position) =>
                        Put(Metal,Steel,new Vector3(x,mid,position),new Vector3(.044f,high-low-.003f,.116f),sill,frame,yaw:90);
                    Mullion(z-width*.5f+(j==first ? .026f : 0));
                    if (j==first+lights-1) Mullion(z+width*.5f-.026f);
                    float a=z-width*.5f+(j==first ? .05f : .024f);
                    float b=z+width*.5f-(j==first+lights-1 ? .05f : .024f);
                    Put(Glass,Window,new Vector3(x,mid,(a+b)*.5f),
                        new Vector3(b-a,high-low-.007f,.023f),sill,frame,yaw:90);
                }
            }
            // Raised perimeter seams and oversailing eaves make the thin steel profile legible.
            for (int i=0;i<2;i++)
            {
                float x=(2*i-1)*1.926f;
                var roof=Put(Metal,Seam,new Vector3(x,Height(-.18f)+.08f,-.18f),
                    new Vector3(3.85f,.143f,6.82f),end[i,0],end[i,1],angle);
                foreach (int k in new[]{-1,1})
                {
                    float z=-.18f+k*3.41f*Cos(angle*Deg2Rad);
                    Put(Beam,DarkWood,new Vector3(x,Height(z)-.091f,z),new Vector3(3.84f,.168f,.065f),roof, pitch:angle);
                }
                if (i==0)
                {
                    var flue=Put(Metal,Steel,new Vector3(-2.01f,Height(1.24f)+.656f,1.24f),
                        new Vector3(.27f,.967f,.27f),roof);
                    Put(Metal,Steel,new Vector3(-2.01f,Height(1.24f)+1.188f,1.24f),
                        new Vector3(.41f,.093f,.41f),flue);
                }
            }

            // Interior fittings are made of ordinary members, bolted to the
            // same floor that gives way when the uphill foundation is lost.
            void Trestle(float z,float length,float height,float breadth)
            {
                float x=lot%2==0 ? -1.55f : -1.83f;
                var size=new Vector3(.081f,height-.055f,breadth-.124f);
                float spread=length*.5f-.18f;
                var a=Put(Beam,DarkWood,new Vector3(x-spread,size.y*.5f,z),size,floor[0]);
                var b=Put(Beam,DarkWood,new Vector3(x+spread,size.y*.5f,z),size,floor[0]);
                Put(Beam,DarkWood,new Vector3(x,.18f,z),new Vector3(2*spread-.083f,.098f,.083f),a,b);
                Put(Board,Deck,new Vector3(x,height-.027f,z),new Vector3(length,.054f,breadth),a,b);
            }
            Trestle(-.56f,1.83f,.764f,.76f);
            Trestle(-1.34f,1.71f,.448f,.35f);
            if (lot%3!=1) Trestle(.22f,1.71f,.448f,.35f);
            var leftSide=Put(Metal,Steel,new Vector3(.48f,.74f,2.04f),new Vector3(.041f,1.48f,.45f),floor[1]);
            var rightSide=Put(Metal,Steel,new Vector3(2.78f,.74f,2.04f),leftSide.Size,floor[1]);
            for (int j=0;j<4;j++)
                Put(Board,Deck,new Vector3(1.63f,.156f+j*.43f,2.04f),
                    new Vector3(2.255f,.049f,.434f),leftSide,rightSide);
            var hearth=Put(Concrete,Cement,new Vector3(-2.01f,.049f,1.24f),new Vector3(.88f,.098f,.847f),floor[0]);
            var stove=Put(Metal,Stove,new Vector3(-2.01f,.422f,1.24f),new Vector3(.573f,.648f,.426f),hearth);
            Put(Metal,Steel,new Vector3(-1.805f,.493f,1.007f),new Vector3(.024f,.158f,.039f),stove);
            float ceiling=Height(1.24f)-.014f;
            Put(Metal,Steel,new Vector3(-2.01f,(ceiling+.746f)*.5f,1.24f),new Vector3(.15f,ceiling-.746f,.15f),stove);
            if (lot%2==0)
            {
                for (int side=0;side<2;side++)
                {
                    float x=(side*2-1)*3.237f;
                    float h=Height(-3.36f)-.015f;
                    Put(Beam,DarkWood,new Vector3(x,h*.5f,-3.36f),new Vector3(.133f,h,.14f),porch[side]);
                }
            }

            // Place the low end using both edges of the path, then bound every tread
            // against the rising terrain. The supporting stringers finish under the last riser.
            const float run=.286f, start=3.7f;
            float Clearance(int j)
            {
                float d=float.MaxValue;
                for (int side=-1;side<=1;side++)
                for (int k=0;k<=1;k++)
                    d=Min(d,-Ground(new Vector3(.85f+side*.78f,0,-start-run*(j+k))));
                return d;
            }
            int stair=1;
            float rise=.228f;
            for (int j=0;j<24;j++)
            {
                float limit=(Clearance(j)-.29f)/(j+1);
                if (limit<=rise || j==23)
                {
                    stair=j+1;
                    rise=Max(.035f,Min(rise,limit));
                    break;
                }
            }
            float grade=Atan(rise/run)*Rad2Deg;
            float rate=Sqrt(rise*rise+run*run);
            float cosine=Cos(grade*Deg2Rad);
            float endK=Max(.77f,stair-.86f);
            float StringerHeight(float k) => -rise*(k+1)-.075f-.062f/cosine;
            Piece Stringer(float x)
            {
                float last=Max(.32f,endK-.25f);
                var local=new Vector3(x,0,-start-run*last);
                float bottom=Ground(local)-.24f;
                float top=StringerHeight(last)-.062f/cosine-.063f*rise/run;
                var foot=Put(Beam,DarkWood,local+Vector3.up*((bottom+top)*.5f),
                    new Vector3(.122f,Max(.065f,top-bottom),.112f));
                return Put(Beam,DarkWood,new Vector3(x,StringerHeight(endK*.5f),-start-run*endK*.5f),
                    new Vector3(.107f,.12f,endK*rate),floor[1],foot,pitch:-grade);
            }
            Piece left=Stringer(.27f),right=Stringer(1.43f);
            for (int j=0;j<stair;j++)
                Put(Board,Deck,new Vector3(.85f,-rise*(j+1)-.035f,-start-run*(j+.5f)),
                    new Vector3(1.49f,.07f,run-.01f),left,right);

            void Rail(float x,Piece support)
            {
                float middle=stair*.5f;
                float Y(float k) => .975f-rise*(k+.5f);
                int panels=Max(1,CeilToInt(stair/5f));
                for (int j=0;j<=panels;j++)
                {
                    float k=Lerp(.46f,stair-.46f,j/(float)panels);
                    float y=Y(k)-.067f/cosine;
                    float bottom=StringerHeight(k);
                    Put(Metal,Steel,new Vector3(x,(y+bottom)*.5f,-start-run*k),
                        new Vector3(.051f,y-bottom,.052f),support);
                }
                Put(Beam,DarkWood,new Vector3(x,Y(middle),-start-run*middle),
                    new Vector3(.094f,.082f,stair*rate),support,pitch:-grade);
                Put(Metal,Steel,new Vector3(x+(x<.85f ? -.039f : .039f),Y(middle)-.41f,-start-run*middle),
                    new Vector3(.021f,.025f,stair*rate),support,pitch:-grade);
            }
            if (stair>3)
            {
                Rail(.053f,left);
                Rail(1.647f,right);
            }

            void Guard(float from,float to,int i)
            {
                float z=-3.53f;
                int sections=CeilToInt((to-from)/1.55f);
                for (int j=0;j<=sections;j++)
                    Put(Metal,Steel,new Vector3(Lerp(from,to,j/(float)sections),.471f,z),
                        new Vector3(.056f,.94f,.056f),floor[i]);
                Put(Beam,DarkWood,new Vector3((from+to)*.5f,.988f,z),new Vector3(to-from+.08f,.09f,.108f),floor[i]);
                for (int k=0;k<2;k++)
                    Put(Metal,Steel,new Vector3((from+to)*.5f,.34f+k*.31f,z-.046f),
                        new Vector3(to-from,.025f,.027f),floor[i]);
            }
            Guard(-3.25f,-.034f,0);
            Guard(1.74f,3.25f,1);
        }
    }
}
