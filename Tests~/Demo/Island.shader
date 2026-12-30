Shader "Hidden/PavX/Island" {
SubShader { Pass {
Cull Off
CGPROGRAM
#pragma vertex vert
#pragma fragment frag
#include "UnityCG.cginc"
struct data {float4 pos:SV_POSITION; float4 c:COLOR;};
data vert(float4 p:POSITION,float3 n:NORMAL,float4 c:COLOR){
 data o;
 o.pos=UnityObjectToClipPos(p);
 float lit=saturate(dot(UnityObjectToWorldNormal(n),normalize(float3(-.6,.9,-.35))));
 o.c=float4(c.rgb*(float3(.56,.65,.76)+lit*float3(.55,.48,.35)),1);
 return o;
}
float4 frag(data i):SV_Target{return i.c;}
ENDCG
} } }
