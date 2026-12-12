// Semi-transparent monochrome "ghost" for the tutorial officer: depth prepass so the body does not show its own back faces.
Shader "TrafficDemo/MonoGhost"
{
    Properties
    {
        _Value ("Value", Range(0,1)) = 0.9
        _Alpha ("Alpha", Range(0,1)) = 0.35
        _Rim ("Rim", Range(0,4)) = 1.5
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Pass { ZWrite On ColorMask 0 }
        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"
            half _Value, _Alpha, _Rim;
            struct appdata { float4 vertex : POSITION; float3 normal : NORMAL; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct v2f { float4 pos : SV_POSITION; float rim : TEXCOORD0; UNITY_VERTEX_OUTPUT_STEREO };
            v2f vert (appdata v)
            {
                v2f o; UNITY_SETUP_INSTANCE_ID(v); UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                float3 n = normalize(UnityObjectToWorldNormal(v.normal));
                float3 vd = normalize(WorldSpaceViewDir(v.vertex));
                o.rim = pow(1 - saturate(dot(n, vd)), _Rim);
                return o;
            }
            fixed4 frag (v2f i) : SV_Target { return fixed4(_Value.xxx, saturate(_Alpha + i.rim * 0.5)); }
            ENDCG
        }
    }
}
