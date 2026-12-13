// Relative to the object's current pivot. Work in camera-relative world
// space for every pass, including depth and shadow maps. No collider moves.
float _ESBack;

void MoveBetweenSamples(inout float3 p, inout float3 n)
{
    if (_ESBack<=0 || _ESBackTurn.w<=0) return;
    float4 turn=normalize(lerp(float4(0,0,0,1),_ESBackTurn,_ESBack));
    float3 pivot=TransformObjectToWorld(float3(0,0,0));
    float3 d=p-pivot;
    p+=_ESBackShift.xyz*_ESBack + 2*cross(turn.xyz,cross(turn.xyz,d)+turn.w*d);
    n+=2*cross(turn.xyz,cross(turn.xyz,n)+turn.w*n);
}
