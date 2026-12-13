// End grain. Resolve individual spring and latewood bands only while they
// cover a pixel. Small radial checks start at the bark, not at the centre.
float3 EndGrain(float2 slice,float radius,float variation,float worn,float broken,out float3 relief)
{
    float2 wobble=CloudNoise(slice*.129+variation*3.48,.83).xy-.5;
    float2 delta=slice+radius*(float2(.11,.045)*(2*variation-1)+.087*wobble);
    float r=length(delta*float2(1.024,.967));
    float rel=r/max(.01,radius);
    float grain=Noise(slice*187+variation);
    float pores=Noise(slice*float2(422,231)+variation);
    float earlywood=Noise(slice*11+variation*17);
    float phase=r*(86+48*variation)+.54*sin(47*r)+.22*earlywood+.043*grain;
    float growth=sin(phase*6.2831853);
    float winter=smoothstep(.18,1,growth);
    float resolved=1-smoothstep(.17,.65,fwidth(phase));
    float opacity=1-.43*max(worn,broken);
    float sap=smoothstep(.66,.93,rel+.075*earlywood);
    float3 tone=lerp(float3(.39,.199,.073),float3(.64,.418,.215),sap);
    tone*=1.04+(.039+.17*opacity)*(.37-winter)*resolved+.084*earlywood;
    tone*=.84+.18*grain+.102*pores;
    float angle=(atan2(delta.y,delta.x)*.159155+.5)*11+variation;
    float seed=Hash21(float2(fmod(floor(angle),11),variation));
    float split=abs(frac(angle)-(.26+.41*seed)+.052*(grain-.5)+.065*(earlywood-.5))*r*.571;
    float crack=1-smoothstep(.00006,.00129+fwidth(r)*.45,split);
    crack*=smoothstep(.51*seed+.13,.39+.54*seed,rel)*smoothstep(.41,.83,seed);
    float bark=smoothstep(.88,.97,length(slice)/max(.01,radius)+.055*grain);
    tone=lerp(tone,float3(.092,.063,.042)*(.6+.74*grain),bark);
    tone*=1-crack*min(.91,.002/max(.0001,fwidth(r)));
    tone*=1-.43*worn;
    float fibres=Noise(slice*float2(138,27)+.91*earlywood);
    relief=float3(grain-.5,pores-.5,earlywood-.5)*.29;
    relief.xz+=normalize(delta+1e-6)*resolved*growth*.18;
    return tone*lerp(1,.53+.49*fibres+.24*pores,broken);
}

// Reconstruct boards in the unbroken panel's coordinates. Never project
// deck boards vertically down the exposed edge of a stair tread.
float3 Boards(float3 p,float3 n,float3 size,float treatment,float lot,float variation,out float3 perturb)
{
    bool deck=treatment==4;
    float breadth=deck ? size.z : size.x;
    float lengthwise=deck ? p.x : p.y;
    float widthwise=deck ? p.z : p.x;
    float thickness=deck ? p.y : p.z;
    float facing=deck ? abs(n.y) : abs(n.z);
    float cap=deck ? abs(n.x) : abs(n.y);
    float slots=max(1,round(breadth*(deck ? 5.45 : 6.62)));
    float joint=saturate(.5+widthwise/max(.02,breadth))*slots;
    float cell=min(slots-1,floor(joint));
    float slat=Hash21(float2(cell,variation*337));
    float coord=joint-cell-.5;
    float endFace=step(.75,cap);
    float front=step(.75,facing);
    float2 uv=float2((front+endFace)>.5 ? widthwise : thickness,endFace>.5 ? thickness : lengthwise);
    uv=uv*float2(.79,.56)+float2(slat,variation*1.31+slat*.19);
    float3 woodTex=TEX(_ESTimber,uv);
    float2 texNormal=TEX(_ESTimberN,uv).xy*2-1;
    float2 UV=float2(widthwise,lengthwise);
    float3 stain=lerp(float3(2.31,1.53,1.11),float3(1.02,.76,.53),frac(lot*.534));
    if (treatment==3) stain=float3(.69,.41,.25);
    if (deck) stain=float3(1.83,1.52,1.16);
    float wear=Noise(UV*float2(42,1.97)+slat);
    float groove=.5-abs(coord);
    float footprint=fwidth(joint);
    float gap=1-smoothstep(.009,.024+min(.07,footprint*.49),groove);
    gap*=min(1,.13/max(.001,footprint))*saturate(facing+cap);
    float side=coord<0 ? -1 : 1;
    float lip=gap*saturate(1-abs(.019-groove)*36);
    float3 colour=woodTex*stain*(.89+.24*slat)*(.86+.23*wear);
    colour*=1-.65*gap;
    colour*=1-.29*endFace;
    // Small fasteners near the ends and dark runoff under the heads.
    float along=(deck ? size.x : size.y)*.5-abs(lengthwise);
    float u=abs(coord)*breadth/slots;
    float2 metal=float2(u-.039,along-min(.083,(deck ? size.x : size.y)*.186));
    float d=length(metal);
    float head=1-smoothstep(.0041,.0068+min(.005,fwidth(d)*.53),d);
    float iron=(deck ? n.y : -n.z)>.7 && (deck || treatment==2) ? 1 : 0;
    iron*=saturate(1-fwidth(along)*49);
    float mark=1-smoothstep(.002,.018,length(metal*float2(1,.37)));
    colour*=1-mark*.29*iron;
    colour=lerp(colour,float3(.066,.048,.032),head*iron);
    texNormal.x+=lip*side*.67;
    texNormal+=metal*head*iron*90;
    float3 across=deck ? float3(0,0,1) : float3(1,0,0);
    float3 alongAxis=deck ? float3(1,0,0) : float3(0,1,0);
    float3 shortAxis=deck ? float3(0,1,0) : float3(0,0,1);
    perturb=lerp(shortAxis,across,saturate(facing+cap))*texNormal.x+lerp(alongAxis,shortAxis,cap)*texNormal.y;
    return colour;
}

// The cross checks break ashy wood into dark facets. Use material-space
// grain directions so the cracks stay on an ember after it falls or splits.
float3 Charcoal(float3 p,float3 n,float3 dimensions,float radius,float seed,
    float roundWood,float burn,float wet,float heat,float range,out float3 relief,out float ember)
{
    float2 plane;
    float3 across,along;
    if (roundWood>.5 && abs(n.y)<.81)
    {
        float turns=max(6,round(6.283185*radius*26));
        float angle=atan2(p.z,p.x)*.159155;
        plane=float2(angle*turns/26,p.y);
        across=float3(-n.z,0,n.x);
        along=float3(0,1,0);
    }
    else
    {
        float3 axis=dimensions.y>max(dimensions.x,dimensions.z) ? float3(0,1,0) :
            dimensions.z>dimensions.x ? float3(0,0,1) : float3(1,0,0);
        if (roundWood>.5) axis=float3(0,0,1);
        if (abs(dot(axis,n))>.81) axis=abs(n.x)>.7 ? float3(0,0,1) : float3(1,0,0);
        along=normalize(axis-n*dot(axis,n));
        across=cross(n,along);
        plane=float2(dot(across,p),dot(along,p));
    }

    float2 q=plane+float2(.67,.93)*seed;
    float lod=max(.15,log2(.34+range*.36));
    float3 grain=CloudNoise(q*float2(1.26,.48),lod);
    float2 warp=float2(.69*q.x+.26*q.y,-.21*q.x+.64*q.y);
    float3 scale=CloudNoise(warp,lod);
    float3 fleck=CloudNoise(q*float2(9.7,4.8)+grain.xy*.37+scale.xy*.16,lod+.82);
    float3 fine=CloudNoise(warp*26+fleck.xy*.19,lod+1.93);
    // Nearest two distorted wood cells. Fissures meander along the fibres
    // and are interrupted by unburnt slivers and detached ash.
    float2 uv=plane*float2(36.5,17.3)+.81*(grain.xy-.5)+.26*(fleck.xz-.54)+.167*(fine.xy-.5);
    uv.x+=1.79*(scale.y-.5);
    float2 cell=floor(uv),jitter=frac(uv);
    float2 best=4,centre=0;
    float tint=0;
    [unroll] for (int i=-1;i<=1;++i)
    [unroll] for (int j=-1;j<=1;++j)
    {
        float2 offset=float2(j,i);
        float2 at=cell+offset;
        float2 random=float2(Hash21(at),Hash21(at+float2(76.1,86.31)));
        float2 delta=offset+.061+.878*random-jitter;
        float ds=dot(delta,delta);
        if (ds<best.x)
        {
            best=float2(ds,best.x);
            centre=delta;
            tint=random.x;
        }
        else best.y=min(best.y,ds);
    }
    float clear=sqrt(best.y)-sqrt(best.x);
    float contrast=1-smoothstep(2.2,8.7,range);
    float rib=(1-smoothstep(.028,.19,clear))*contrast;
    float gap=.021+.045*grain.x+.021*fleck.y;
    float crack=(1-smoothstep(0,gap,clear))*contrast;
    relief=-(across*centre.x+along*centre.y*.67)*(.92+1.12*rib)*contrast;
    relief+=across*(fleck.x-.5)+along*(fleck.y-.5)*.82;
    float dust=.21*scale.x+.28*fleck.x+.19*grain.x+.17*tint+.15*fine.x;
    float ash=smoothstep(.51,.83,dust+.105*burn-.068*heat)*(.23+.77*burn);
    float3 black=float3(.033,.029,.027)*(.14+.35*grain.z+.28*tint+.43*fleck.x+.29*fine.z);
    float3 chalk=float3(.24,.223,.216)*(.21+.94*fine.x);
    float3 col=lerp(black,chalk,ash*ash);
    float slits=1-smoothstep(.01,.19,abs(fleck.z-.58));
    float flakes=smoothstep(.58,.89,grain.x*.26+fleck.y*.31+tint*.19+fine.x*.34);
    col+=float3(.091,.087,.081)*flakes*contrast;
    col*=1-saturate(.77*crack+.27*rib+.31*slits);
    float hotZone=smoothstep(.43,.781,.32*scale.x+.31*grain.y+.24*fleck.x+.18*fine.z);
    ember=(.046*flakes+(.036+.82*hotZone)*crack+slits*hotZone*.087*contrast)*(1-.73*ash);
    return col*lerp(1,.39,wet);
}
