Shader "Hidden/PartyQuest/ReferenceDepth"
{
    SubShader
    {
        Pass
        {
            Cull Off
            ZWrite On
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            struct Output { float4 position : SV_POSITION; float depth : TEXCOORD0; };
            Output vert(appdata_base input)
            {
                Output output;
                output.position = UnityObjectToClipPos(input.vertex);
                output.depth = -UnityObjectToViewPos(input.vertex).z;
                return output;
            }
            float4 frag(Output input) : SV_Target { return float4(input.depth, 0, 0, 1); }
            ENDCG
        }
    }
}
