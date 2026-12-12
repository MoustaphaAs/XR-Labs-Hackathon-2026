// Low-lying mist puffs (particles): alpha-blended texture x vertex colour, faded out near the camera (no full-screen sheets in
// the headset, less overdraw) and blended into the scene fog with distance. Built-in render pipeline, single pass, mobile-safe.
Shader "TrafficDemo/Mist"
{
    Properties
    {
        _MainTex ("Puff (alpha)", 2D) = "white" {}
        _Color ("Tint", Color) = (1,1,1,0.3)
        _NearFade ("Camera fade start (m)", Float) = 1.5
        _NearFadeRange ("Camera fade range (m)", Float) = 3.5
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" "PreviewType"="Plane" }
        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off Cull Off Lighting Off
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"
            sampler2D _MainTex; float4 _MainTex_ST; fixed4 _Color; float _NearFade, _NearFadeRange;
            struct appdata { float4 vertex : POSITION; float2 uv : TEXCOORD0; fixed4 color : COLOR; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; fixed4 color : COLOR; float fade : TEXCOORD1; UNITY_FOG_COORDS(2) UNITY_VERTEX_OUTPUT_STEREO };
            v2f vert (appdata v)
            {
                v2f o; UNITY_SETUP_INSTANCE_ID(v); UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex); o.uv = TRANSFORM_TEX(v.uv, _MainTex); o.color = v.color * _Color;
                float d = length(UnityObjectToViewPos(v.vertex));
                o.fade = saturate((d - _NearFade) / max(0.01, _NearFadeRange));
                UNITY_TRANSFER_FOG(o, o.pos);
                return o;
            }
            fixed4 frag (v2f i) : SV_Target
            {
                fixed4 c = i.color; c.a *= tex2D(_MainTex, i.uv).a * i.fade;
                UNITY_APPLY_FOG(i.fogCoord, c);
                return c;
            }
            ENDCG
        }
    }
}
