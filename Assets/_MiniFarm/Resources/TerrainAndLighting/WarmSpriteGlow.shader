// Small shared Built-in sprite pass. No post-processing, URP or realtime light.
// Source Y sorting still decides whether a foreground character covers the glow.
Shader "MiniFarm/GD12/WarmSpriteGlow"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {}
        _Color ("Tint", Color) = (1,1,1,1)
        _GlowGain ("Warm emission", Range(0,3)) = 1.65
        [MaterialToggle] PixelSnap ("Pixel snap", Float) = 0
        [HideInInspector] _RendererColor ("RendererColor", Color) = (1,1,1,1)
        [HideInInspector] _Flip ("Flip", Vector) = (1,1,1,1)
        [PerRendererData] _AlphaTex ("External Alpha", 2D) = "white" {}
        [PerRendererData] _EnableExternalAlpha ("Enable External Alpha", Float) = 0
    }
    SubShader
    {
        Tags
        {
            "Queue"="Transparent" "IgnoreProjector"="True"
            "RenderType"="Transparent" "PreviewType"="Plane"
            "CanUseSpriteAtlas"="True"
        }
        Cull Off
        Lighting Off
        ZWrite Off
        Blend One One
        Pass
        {
            CGPROGRAM
            #pragma target 2.0
            #pragma vertex SpriteVert
            #pragma fragment WarmFragment
            #pragma multi_compile_instancing
            #pragma multi_compile _ PIXELSNAP_ON
            #pragma multi_compile _ ETC1_EXTERNAL_ALPHA
            #include "UnitySprites.cginc"

            half _GlowGain;

            half4 WarmFragment(v2f input) : SV_Target
            {
                half4 color = SampleSpriteTexture(input.texcoord) * input.color;
                // Preserve soft alpha in RGB; additive alpha stays zero so this
                // pass does not alter the render target's coverage.
                return half4(color.rgb * color.a * _GlowGain, 0);
            }
            ENDCG
        }
    }
    Fallback "Sprites/Default"
}
