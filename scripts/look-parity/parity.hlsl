// Runs the shared shader on one sample per pixel. Each row of Data holds one sample.
#include "aRigAnime.hlsl"
Texture2D<float4> Data;
float4 main(float4 at : SV_Position) : SV_Target
{
    int y = (int)at.x + (int)at.y * 64;
    #define D(i) Data.Load(int3(i, y, 0))
    ARigStyle mat = ARigDecode(D(0), D(1), D(2), D(3), D(4), D(5), D(6), D(7), D(8), D(9));
    ARigLight l;
    l.keyDir = D(10).xyz; l.rimStrength = D(10).w; l.keyColor = D(11).xyz; l.shadowDepth = D(11).w;
    l.rimDir = D(12).xyz; l.soft = D(12).w; l.rimColor = D(13).xyz; l.hairSheen = D(13).w;
    l.ambient = D(14).xyz; l.sss = D(14).w; l.skyColor = D(15).xyz; l.bounce = D(15).w;
    l.bounceColor = D(16).xyz; l.environment = D(16).w; l.lit = 1.0;
    float3 glow;
    return float4(ARigShade(D(17).xyz, D(18).xyz, D(19).xyz, float2(D(17).w, D(18).w), mat, l, glow), 1.0);
}
