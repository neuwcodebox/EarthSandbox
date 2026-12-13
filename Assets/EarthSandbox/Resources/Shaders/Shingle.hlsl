struct InputData
{
    float3 position : POSITION;
    float3 normal : NORMAL;
    float4 anchor : TEXCOORD0;
    float4 tint : COLOR;
    UNITY_VERTEX_INPUT_INSTANCE_ID
};
struct Varyings
{
    float4 pos : SV_Position;
    float3 rws : TEXCOORD0;
    float4 colour : TEXCOORD1;
    float3 n : TEXCOORD2;
};

Varyings Vert(InputData a)
{
    UNITY_SETUP_INSTANCE_ID(a);
    Varyings o=(Varyings)0;
    o.pos=float4(0,0,-1,-1);
    float3 centre=float3(a.anchor.x,0,a.anchor.y);
    float2 root=GetAbsolutePositionWS(TransformObjectToWorld(centre)).xz;
    float2 gradient;
    float disturbed;
    float h=ContactHeight(root,gradient,disturbed);
    float3 p=float3(root.x,h,root.y);
    float reach=lerp(8,22,smoothstep(.018,.125,a.anchor.z));
    float distance=length(GetCameraRelativePositionWS(p));
    float hrel=h-MeanWaterLevel(root.y);
    if (distance>=reach || abs(hrel)>2 || disturbed>.33 || max(abs(root.x),abs(root.y))>=(_ESDomain.x-.01))
        return o;

    float coarse=CloudNoise(root*.027,.68).y;
    float fine=CloudNoise(root*.139,.09).x;
    float path=_ESTrails.SampleLevel(sampler_ESTrails,root/(_ESDomain.y+.5)+.5,0).r;
    float bar=smoothstep(-2,-.43,hrel)*(1-smoothstep(.29,1.54,hrel));
    bar*=1-smoothstep(.55,1.19,length(gradient));
    float size=smoothstep(-.08,.094,bar*(.2+coarse*.9+fine*.63)-a.anchor.w);
    size*=1-smoothstep(.02,.33,disturbed);
    size*=1-smoothstep(.04,.51,path);
    size*=1-smoothstep(reach*.61,reach,distance);
    if (size<.04 || HeatAt(root).w>.08) return o;

    float3 d=TransformObjectToWorldDir(a.position-centre,false);
#ifdef CONTACT
    float strength=1-smoothstep(7,14,distance);
    if (strength<.015) return o;
    float2 xy=root+(d.xz-_Sunward.xz*a.anchor.z*.29)*size;
    float2 localSlope;
    float localShift;
    float y=ContactHeight(xy,localSlope,localShift);
    float3 samplePoint=float3(xy.x,y+.0018,xy.y);
    p=samplePoint+MotionAt(xy).xyz;
    o.colour=float4(a.tint.xy,0,strength);
#else
    d.y+=dot(gradient,d.xz);
    float3 n=TransformObjectToWorldNormal(a.normal);
    n.xz-=gradient*n.y;
    p+=MotionAt(root).xyz+size*d;
    o.colour=a.tint;
    o.n=normalize(n);
#endif
    o.rws=GetCameraRelativePositionWS(p);
    o.pos=TransformWorldToHClip(o.rws);
    return o;
}
