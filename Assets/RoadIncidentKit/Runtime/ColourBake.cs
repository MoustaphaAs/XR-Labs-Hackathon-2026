using System;
using UnityEngine;
namespace RoadIncidents
{
    // Call once from the host scene builder. Save the returned textures as assets, cache
    // by source + tint, and use white as the final material colour to avoid double tint.
    public static class ColourBake
    {
        public static Color OfficerTint(string slot)
        {
            string s=(slot??"").ToLowerInvariant();
            if(s.Contains("vest") || s.Contains("reflect"))return RoadFx.Hex(0xdaed51);
            if(s.Contains("shirt"))return RoadFx.Hex(0x87bada);
            if(s.Contains("pant")||s.Contains("trouser"))return RoadFx.Hex(0x223653);
            if(s.Contains("boot"))return RoadFx.Hex(0x1e2732);
            if(s.Contains("skin")||s.Contains("nail"))return RoadFx.Hex(0xc98d68);
            if(s.Contains("brow")||s.Contains("hair")||s.Contains("scalp"))return RoadFx.Hex(0x423122);
            return Color.white;
        }
        // Albedo only. Do not feed compressed normals, masks, or lighting into this method.
        public static Texture2D Albedo(Texture source,Color srgbTint,string assetName,int maxSide=1024)
        {
            int w=source?source.width:8,h=source?source.height:8;
            float k=Mathf.Clamp((float)Math.Max(8,maxSide)/Math.Max(w,h),.001f,1);
            w=Math.Max(1,Mathf.RoundToInt(w*k));h=Math.Max(1,Mathf.RoundToInt(h*k));
            var tex=new Texture2D(w,h,TextureFormat.RGBA32,true,false);tex.name=assetName;
            tex.wrapMode=source?source.wrapMode:TextureWrapMode.Repeat;
            if(source)
            {
                var old=RenderTexture.active;
                var tmp=RenderTexture.GetTemporary(w,h,0,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB);
                try{
                    Graphics.Blit(source,tmp);RenderTexture.active=tmp;
                    tex.ReadPixels(new Rect(0,0,w,h),0,0,false);
                } finally{RenderTexture.active=old;RenderTexture.ReleaseTemporary(tmp);}
            }
            Color32[] pixels=source?tex.GetPixels32():new Color32[w*h];
            for(int i=0;i<pixels.Length;i++)
            {
                Color p=source?(Color)pixels[i]:Color.white;
                pixels[i]=new Color(p.r*srgbTint.r,p.g*srgbTint.g,p.b*srgbTint.b,p.a);
            }
            tex.SetPixels32(pixels);tex.Apply(true,false);return tex;
        }
    }
}
