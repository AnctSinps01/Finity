using System;
using UnityEngine;

namespace FinityDemo
{
    // The optical tables depend only on the shell and mean ground albedo, never
    // on the camera, sun direction, parcel cut or origin rebases.
    internal sealed class PlanetAtmosphere : IDisposable
    {
        readonly RenderTexture sunlight;
        readonly RenderTexture diffuse;
        readonly Material integrate;
        readonly Material bloom;
        readonly RenderTexture[] levels = new RenderTexture[5];
        bool active;
        static readonly int Transmission = Shader.PropertyToID("_AirTransmission");
        static readonly int Diffuse = Shader.PropertyToID("_AirDiffuse");
        static readonly int Sun = Shader.PropertyToID("_AirSun");
        static readonly int Energy = Shader.PropertyToID("_AirEnergy");
        static readonly int Active = Shader.PropertyToID("_AirEnabled");

        public PlanetAtmosphere()
        {
            bloom = new Material(Shader.Find("Hidden/Finity/AtmosphereBloom"))
            {
                hideFlags = HideFlags.HideAndDontSave
            };
            integrate = new Material(Shader.Find("Hidden/Finity/SolarTransmission"))
            {
                hideFlags = HideFlags.HideAndDontSave
            };
            sunlight = Table("Solar transmission",256,128);
            diffuse = Table("Multiple scattering",128,64);
        }

        static RenderTexture Table(string name,int width,int height)
        {
            return new RenderTexture(width,height,0,RenderTextureFormat.ARGBHalf,RenderTextureReadWrite.Linear)
            {
                name = name,
                hideFlags = HideFlags.HideAndDontSave,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
        }

        public void Bind(Vector3 localSun, Color energy, bool enabled)
        {
            active=enabled;
            if(!sunlight.IsCreated() || !diffuse.IsCreated())
            {
                sunlight.Create();
                diffuse.Create();
                var previous = RenderTexture.active;
                try
                {
                    Graphics.Blit(null,sunlight,integrate,0);
                    integrate.SetTexture(Transmission,sunlight);
                    Graphics.Blit(null,diffuse,integrate,1);
                }
                finally { RenderTexture.active = previous; }
            }
            Shader.SetGlobalTexture(Transmission,sunlight);
            Shader.SetGlobalTexture(Diffuse,diffuse);
            Shader.SetGlobalVector(Sun,localSun);
            Shader.SetGlobalVector(Energy,(Vector4)energy);
            Shader.SetGlobalFloat(Active,enabled ? 1 : 0);
        }

        // Optical diffusion is separate from atmospheric transport. Only
        // visible highlights can bloom, so the planet can fully hide the sun.
        public void Composite(RenderTexture source,RenderTexture target)
        {
            if(!active) { Graphics.Blit(source,target); return; }
            try
            {
                var previous=source;
                for(int i=0;i<levels.Length;i++)
                {
                    var level=levels[i]=RenderTexture.GetTemporary(Math.Max(1,previous.width/2),
                        Math.Max(1,previous.height/2),0,RenderTextureFormat.ARGBHalf,RenderTextureReadWrite.Linear);
                    level.filterMode=FilterMode.Bilinear;
                    level.wrapMode=TextureWrapMode.Clamp;
                    Graphics.Blit(previous,level,bloom,i==0 ? 0 : 1);
                    previous=level;
                }
                // Reconstruct progressively. Sampling the coarsest level
                // directly creates a visible grid in otherwise black space.
                for(int i=levels.Length-2;i>=1;i--)
                {
                    var detail=levels[i];
                    var level=levels[i]=RenderTexture.GetTemporary(detail.descriptor);
                    level.filterMode=FilterMode.Bilinear;
                    level.wrapMode=TextureWrapMode.Clamp;
                    bloom.SetTexture("_Halo",detail);
                    Graphics.Blit(previous,level,bloom,2);
                    RenderTexture.ReleaseTemporary(detail);
                    previous=level;
                }
                bloom.SetTexture("_Halo",previous);
                Graphics.Blit(source,target,bloom,3);
            }
            finally
            {
                for(int i=0;i<levels.Length;i++)
                {
                    if(levels[i]!=null) RenderTexture.ReleaseTemporary(levels[i]);
                    levels[i]=null;
                }
            }
        }

        public void Dispose()
        {
            Shader.SetGlobalFloat(Active,0);
            Shader.SetGlobalTexture(Transmission,null);
            Shader.SetGlobalTexture(Diffuse,null);
            diffuse.Release();
            GroundSurface.Release(diffuse);
            sunlight.Release();
            GroundSurface.Release(sunlight);
            GroundSurface.Release(integrate);
            GroundSurface.Release(bloom);
        }
    }
}
