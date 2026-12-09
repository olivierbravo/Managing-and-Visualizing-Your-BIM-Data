// Relief du panorama : couleur par sommet (altitude), éclairage diffus simple et brume
// atmosphérique avec la distance, qui détache les plans successifs comme sur une vraie vue.
Shader "LidarScope/TerrainVertexColor"
{
    Properties
    {
        _Ambient ("Ambiance", Range(0, 1)) = 0.45
        _FogColor ("Brume", Color) = (0.74, 0.82, 0.92, 1)
        _FogDistance ("Distance de brume (m)", Float) = 45000
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        Pass
        {
            Tags { "LightMode"="ForwardBase" }
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            #include "Lighting.cginc"

            float _Ambient, _FogDistance;
            float4 _FogColor;

            struct appdata { float4 vertex : POSITION; float3 normal : NORMAL; float4 color : COLOR; };
            struct v2f { float4 pos : SV_POSITION; float4 col : COLOR; float3 n : TEXCOORD0; float dist : TEXCOORD1; };

            v2f vert (appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.col = v.color;
                o.n = UnityObjectToWorldNormal(v.normal);
                o.dist = distance(mul(unity_ObjectToWorld, v.vertex).xyz, _WorldSpaceCameraPos);
                return o;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                float l = saturate(dot(normalize(i.n), normalize(_WorldSpaceLightPos0.xyz)));
                float3 c = i.col.rgb * (_Ambient + (1 - _Ambient) * l * _LightColor0.rgb);
                float f = saturate(i.dist / _FogDistance);
                return fixed4(lerp(c, _FogColor.rgb, f * f * 0.85), 1);
            }
            ENDCG
        }
    }
}
