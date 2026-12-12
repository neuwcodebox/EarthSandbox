#ifndef ES_ORBIT
#define ES_ORBIT

float3 Orbital(float3 d,float3 eye,float3 local)
{
    // Sphere in megametres. Use height above the curved horizon, even
    // when the observer is several hundred km from the tangent point.
    float3 e=eye*.000001+float3(0,6.371,0);
    float r=length(e);
    float h=max(.00001,r-6.371);
    float tangent=sqrt(h*(h+12.742));
    float b=dot(d,e);
    float y=(b+tangent)/r;
    float sun=saturate(dot(d,_Sunward));
    float night=smoothstep(.007,.057,h);
    float3 top=float3(.0013,.0024,.0057)+float3(.021,.093,.25)*exp(-h*64);
    float3 rim=lerp(float3(.61,.76,.95),float3(.19,.56,1.34),night);
    float halo=exp(-abs(y)*lerp(7.1,44,night));
    float3 haze=rim*halo*(1+.52*pow(sun,8));
    float3 sky=top+haze+pow(sun,710)*.62+smoothstep(.99997,1,sun)*79;
    float3 planet=0;
    if (y<.012)
    {
        float t=max(0,-b-sqrt(max(0,b*b-tangent*tangent)));
        float3 q=e+t*d;
        float2 landUV=q.xz;
        float3 hills=CloudNoise(landUV*1.28,.81);
        float2 rugged=landUV*3.13+.06*hills.xz;
        float3 folds=CloudNoise(rugged,1.1);
        float3 scree=CloudNoise(rugged*5.6,.73);
        float2 coast=hills.rg-.5;
        float coastZ=q.z+(.21*coast.y+.148*coast.x+.034*(folds.r-.51)+.005*scree.r);
        coastZ=lerp(q.z+.003*(folds.r-.49),coastZ,smoothstep(.001,.064,length(q.xz)));
        float shelf=1-smoothstep(0,.041,abs(coastZ));
        float3 water=lerp(float3(.009,.042,.13),float3(.024,.175,.207),shelf);
        water+=float3(.61,.71,.81)*pow(saturate(dot(reflect(d,normalize(q)),_Sunward)),64);
        float relief=saturate(folds.y*.73+.62*folds.z+.31*scree.r);
        float3 rock=lerp(float3(.052,.118,.056),float3(.256,.21,.148),saturate(folds.x*1.2-.23));
        rock=lerp(rock,float3(.81,.82,.84),smoothstep(.926,1.13,relief+(.68-hills.y)*.42));
        rock*=.36+.89*scree.b;
        float3 ground=lerp(water,rock,smoothstep(-.001,.001,coastZ));
        float2 upper=landUV*2.2+float2(.091,-.27)-_ESCloud.xy*.000001;
        float3 cloud=CloudNoise(upper+folds.xy*.027,.73);
        float2 cirrus=upper*float2(2.71,10.54)+cloud.xy*.21;
        float3 flecks=CloudNoise(cirrus,1.22);
        float2 detailUV=landUV*47.6+.062*cloud.xy;
        float3 detail=CloudNoise(detailUV,.48);
        float3 filaments=CloudNoise(detailUV*4.26+.13*detail.xz,1.5);
        float cloudiness=cloud.r+.31*(flecks.x-.48)+.12*(scree.z-.54)+_ESCloud.z*.34;
        cloudiness+=.13*(detail.r-.48)+.064*(filaments.r-.55);
        float alpha=smoothstep(.58,.91,cloudiness);
        float3 lit=float3(.95,1,1.06)*(.51+.54*flecks.z+.51*cloud.x);
        lit*=.69+.31*detail.b+.23*filaments.r;
        float rise=1-smoothstep(.008,.046,h);
        ground*=1+rise*(.46*(detail.b-.73)+.25*(filaments.g-.5));
        ground=lerp(ground,lit,alpha*(1-.42*rise));
        float path=1-exp(-min(1.8,t)*2.1-.061);
        planet=lerp(ground,float3(.16,.31,.57),path)+haze*.54;
    }
    float3 colour=lerp(planet,sky,smoothstep(-.006,.006,y));
    return lerp(local,colour,smoothstep(.0008,.0041,h));
}

#endif
