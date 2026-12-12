Shader "RoadIncidents/WeatherSpeck"
{
 SubShader
 {
  Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" }
  ZWrite Off Cull Off Blend SrcAlpha OneMinusSrcAlpha
  Pass
  {
   CGPROGRAM
   #pragma vertex vert
   #pragma fragment frag
   #pragma multi_compile_instancing
   #include "UnityCG.cginc"
   struct App {float4 p:POSITION; fixed4 c:COLOR; float2 uv:TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID};
   struct Out {float4 p:SV_POSITION; fixed4 c:COLOR; float2 uv:TEXCOORD0; UNITY_VERTEX_OUTPUT_STEREO};
   Out vert(App v){
       Out o;
       UNITY_SETUP_INSTANCE_ID(v);
       UNITY_INITIALIZE_OUTPUT(Out,o);
       UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
       o.p=UnityObjectToClipPos(v.p); o.uv=v.uv;o.c=v.c;
       o.c.a*=smoothstep(.55,1.3,-UnityObjectToViewPos(v.p.xyz).z);
       return o;
   }
   fixed4 frag(Out i):SV_Target {
       float2 d=i.uv*2-1;
       return fixed4(i.c.rgb,i.c.a*saturate((1-dot(d,d))*1.6));
   }
   ENDCG
  }
 }
}
