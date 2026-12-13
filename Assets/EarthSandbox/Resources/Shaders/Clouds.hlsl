#ifndef ES_SKY_CLOUDS
#define ES_SKY_CLOUDS

Texture3D<float4> _ESBillows;
static const float CloudBottom=613, CloudHeight=373;

// Fold the large horizontal cover and smaller rounded volumes into a
// common flat bottom and an uneven top. Coordinates are in metres.
float CoreCloud(float3 q,float h,float lod,out float3 shape)
{
    float3 uvw=q*float3(.00051,.00054,.00051);
    uvw.xz+=float2(.29,-.16)*uvw.y;
    float4 loft=_ESBillows.SampleLevel(sampler_ESFractus,uvw,lod);
    float2 weather=CloudNoise(q.xz*.00039+(loft.ga-.5)*.037,2.71+lod).rg;
    shape=loft.gba;
    float local=.42*weather.x+.58*loft.x+.084*(weather.y-.5)+.149*(loft.y-.5);
    float threshold=.674-.356*_ESCloud.z;
    float baseCut=1-smoothstep(0,.113,h);
    float crown=.289*h*h+smoothstep(.79,1,h)*.41;
    return local-threshold-baseCut*.28-crown;
}

// Sample the same wind-sheared field used to draw the visible cloud.
// A broad sample suffices for ground shading. Narrow trails can cross
// the top or bottom of the deck, so integrate their actual sightline.
float CloudCoreAt(float3 p,float lod)
{
    float h=(p.y-CloudBottom)/CloudHeight;
    p.xz-=_ESCloud.xy+_ESSky.zw*(5.4*h);
    float3 unused;
    return CoreCloud(p,h,lod,unused);
}

float ThroughCloud(float3 origin,float3 delta)
{
    // A nearly horizontal sightline can remain inside the layer all
    // the way to the emitter. Keep its optical depth across the horizon.
    float endY=origin.y+delta.y;
    if (max(origin.y,endY)<CloudBottom || min(origin.y,endY)>CloudBottom+CloudHeight) return 1;
    float dyRay=abs(delta.y)<.0001 ? .0001 : delta.y;
    float2 cut=(float2(CloudBottom,CloudBottom+CloudHeight)-origin.y)/dyRay;
    float2 limits=saturate(float2(min(cut.x,cut.y),max(cut.x,cut.y)));
    float dy=limits.y-limits.x;
    if (dy<=0) return 1;
    float density=0;
    [unroll] for (int k=0;k<4;k++)
    {
        float3 p=origin+delta*(limits.x+dy*(.125+.25*k));
        density+=smoothstep(-.033,.11,CloudCoreAt(p,.95));
    }
    return .061+.939*exp2(-.0048*min(970,dy*length(delta))*density);
}

float3 LowClouds(float3 sky,float3 d,float3 eye,float2 pixel,float mu,float horizon)
{
    const float floorY=CloudBottom, height=CloudHeight;
    float vertical=abs(d.y)>.0001 ? d.y : .0001;
    float low=(floorY-eye.y)/vertical;
    float high=(floorY+height-eye.y)/vertical;
    float start=max(0,min(low,high));
    float reach=lerp(2010,10200,smoothstep(40,630,start));
    float stop=min(min(reach,horizon),max(low,high));
    if (start>=stop) return sky;
    float farFade=(1-smoothstep(3700,10020,start))*(1-smoothstep(1800,3560,eye.y));
    float stepCount=lerp(91,37,smoothstep(.144,.97,abs(d.y)));
    stepCount=min(stepCount,7+(stop-start)*.082);
    float ds=(stop-start)/stepCount;
    float jitter=frac(52.982*frac(dot(pixel,float2(.06711056,.00583715))));
    float3 advance=d*ds;
    float3 offset=float3(_ESCloud.x,0,_ESCloud.y);
    float3 position=eye+d*(start+(.397+.206*jitter)*ds)-offset;
    float3 shear=float3(_ESSky.z,0,_ESSky.w)*5.4;
    float trans=1, mean=0;
    float3 sum=0;
    float forward=pow(mu,12);
    float overcast=_ESCloud.z*_ESCloud.z;
    float3 sunlight=float3(1,.936,.837)*(1.74+2.03*forward)*(1-.59*overcast);
    float3 cool=lerp(float3(.176,.246,.337),float3(.073,.107,.162),overcast);
    float lod=clamp(log2(ds*.038),0,2.56);
    [loop] for (int s=0;s<91;s++)
    {
        if (s>=stepCount || trans<.024) break;
        float h=(position.y-floorY)/height;
        float3 q=position-shear*h;
        position+=advance;
        float3 shape;
        float body=CoreCloud(q,h,lod,shape);
        if (body<-.078) continue;
        float4 erode=_ESBillows.SampleLevel(sampler_ESFractus,
            q*.00262+shape*.019+offset*.00019,lod+.33);
        float cuts=dot(erode.xyz-.52,float3(.102,.044,.016));
        float density=smoothstep(-.009,.113,body+cuts+.029*(shape.y-.5));
        if (density<.003) continue;
        float3 unused;
        float dark=CoreCloud(q+_Sunward*67,h+_Sunward.y*(67/height),lod+.15,unused);
        float shade=saturate(1.36*body+5.72*dark+.15+.29*(erode.x-.5));
        float light=exp2(-4.61*shade);
        float powder=.64+.36*smoothstep(.04,.44,density);
        float3 colour=cool*(.82+1.29*h+.44*(erode.y-.49))+sunlight*light*powder;
        colour+=forward*.43*(1-density);
        float alpha=1-exp2(-density*ds*.029);
        sum+=colour*(trans*alpha);
        mean+=(s+.5)*(trans*alpha);
        trans*=1-alpha;
    }
    // Resolve the last wisps on the visible cloud, not on the camera plane.
    if (trans<.999)
    {
        float fog=1-trans;
        float3 front=eye+d*(start+lerp(.33*(stop-start),mean*ds/fog,.18))-offset;
        float2 uv=front.xz+front.y*float2(.43,.13);
        float3 clump=CloudNoise(uv*.0036,1.61);
        float3 wisp=CloudNoise(uv*.0141+clump.zy*.093,1.42);
        float detail=.64*(clump.r-.48)+.32*(wisp.r-.5)+.21*(wisp.b-.55);
        float opacity=saturate(fog+1.13*detail*fog*trans);
        sum*=opacity/fog*(1+.19*detail);
        trans=1-opacity;
    }
    float3 haze=lerp(float3(.749,.837,.938),float3(.43,.536,.671),overcast);
    float air=1-exp(-start*.000131);
    sum=lerp(sum,(1-trans)*haze,air);
    return lerp(sky,sum+trans*sky,farFade);
}

float3 AerialClouds(float3 colour,float3 relative,float2 pixel)
{
    float3 result=colour;
    float3 eye=_WorldSpaceCameraPos;
    [branch] if (eye.y>356 && eye.y<3560)
    {
        float3 dir=normalize(relative);
        float3 veil=LowClouds(colour,dir,eye,pixel,saturate(dot(dir,_Sunward)),length(relative));
        result=lerp(colour,veil,smoothstep(356,594,eye.y));
    }
    return result;
}

#endif
