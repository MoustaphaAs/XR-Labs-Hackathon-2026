// Lit surface shader for the city, vehicles and officer (built-in render pipeline). The name is kept so every existing
// material keeps its reference. Full colour by default (the current design): albedo = texture * colour, with the original
// textures, UVs and cut-out masks. _Saturation 0 gives the earlier monochrome style: luminance * _Tint with contrast.
Shader "TrafficDemo/Mono"
{
    Properties
    {
        _MainTex ("Albedo (RGB)", 2D) = "white" {}
        _Color ("Colour", Color) = (1,1,1,1)
        _AlphaTex ("Cutout mask (R)", 2D) = "white" {}
        _Cutoff ("Cutout", Range(0,1)) = 0.5
        _Tint ("Value multiplier", Range(0,3)) = 1
        _Contrast ("Contrast", Range(0.5,2)) = 1.1
        _Emission ("Self light (value)", Range(0,1)) = 0
        _Saturation ("Colour (0 = monochrome, 1 = full colour)", Range(0,1)) = 1
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        LOD 200
        CGPROGRAM
        #pragma surface surf Lambert addshadow fullforwardshadows
        #pragma shader_feature_local _CUTOUT
        #pragma target 3.0
        sampler2D _MainTex; sampler2D _AlphaTex;
        fixed4 _Color; half _Cutoff, _Tint, _Contrast, _Emission, _Saturation;
        struct Input { float2 uv_MainTex; };
        UNITY_INSTANCING_BUFFER_START(Props)
        UNITY_INSTANCING_BUFFER_END(Props)
        void surf (Input IN, inout SurfaceOutput o)
        {
            fixed4 c = tex2D(_MainTex, IN.uv_MainTex) * _Color;
            #ifdef _CUTOUT
            clip(tex2D(_AlphaTex, IN.uv_MainTex).r - _Cutoff);
            #endif
            half l = dot(c.rgb, half3(0.299, 0.587, 0.114));
            l = saturate((l - 0.5) * _Contrast + 0.5) * _Tint;
            half3 col = lerp(l.xxx, c.rgb * _Tint, _Saturation);
            o.Albedo = col;
            o.Emission = col * _Emission;
            o.Alpha = 1;
        }
        ENDCG
    }
    FallBack "Legacy Shaders/VertexLit"
}
