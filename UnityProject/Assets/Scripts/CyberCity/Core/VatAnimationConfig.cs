using System;
using UnityEngine;

namespace CyberCity.Core
{
    [Serializable]
    public struct VatClipMetadata
    {
        public string clipName;
        public string sourceActionName;
        public int startFrame;
        public int endFrame;
        public int frameCount;
        public bool looping;
    }

    [Serializable]
    internal sealed class VatConfigJsonDto
    {
        public string sourceBlendPath;
        public string sourceFbxPath;
        public string vatMeshFbxPath;
        public string rigName;
        public string meshName;
        public int vertexCount;
        public int textureWidth;
        public int textureHeight;
        public float[] boundsMin;
        public float[] boundsMax;
        public int fps;
        public int totalFrames;
        public string positionTexturePath;
        public string normalTexturePath;
        public VatClipMetadata[] clips;
    }

    /// <summary>
    /// 1:1 Unity ScriptableObject mapping of the Blender-exported Pedestrian_VAT_Config.json metadata.
    /// Shared by Editor asset setup, runtime VAT instanced rendering, and EditMode integrity tests.
    /// </summary>
    [CreateAssetMenu(menuName = "CyberCity/VAT Animation Config", fileName = "PedestrianVatConfig")]
    public sealed class VatAnimationConfig : ScriptableObject
    {
        public string SourceBlendPath;
        public string SourceFbxPath;
        public string VatMeshFbxPath;
        public string RigName;
        public string MeshName;
        public int VertexCount;
        public int TextureWidth;
        public int TextureHeight;
        public Vector3 BoundsMin;
        public Vector3 BoundsMax;
        public int Fps = 30;
        public int TotalFrames;
        public string PositionTexturePath;
        public string NormalTexturePath;
        public VatClipMetadata[] Clips = Array.Empty<VatClipMetadata>();

        public Texture2D PositionTexture;
        public Texture2D NormalTexture;
        public Mesh VatMesh;

        public void PopulateFromJson(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
                throw new ArgumentException("VAT JSON config is empty", nameof(json));

            var dto = JsonUtility.FromJson<VatConfigJsonDto>(json);
            if (dto == null)
                throw new InvalidOperationException("Failed to deserialize VAT JSON config.");

            SourceBlendPath = dto.sourceBlendPath;
            SourceFbxPath = dto.sourceFbxPath;
            VatMeshFbxPath = dto.vatMeshFbxPath;
            RigName = dto.rigName;
            MeshName = dto.meshName;
            VertexCount = dto.vertexCount;
            TextureWidth = dto.textureWidth;
            TextureHeight = dto.textureHeight;
            BoundsMin = dto.boundsMin != null && dto.boundsMin.Length >= 3
                ? new Vector3(dto.boundsMin[0], dto.boundsMin[1], dto.boundsMin[2])
                : Vector3.zero;
            BoundsMax = dto.boundsMax != null && dto.boundsMax.Length >= 3
                ? new Vector3(dto.boundsMax[0], dto.boundsMax[1], dto.boundsMax[2])
                : Vector3.one;
            Fps = dto.fps > 0 ? dto.fps : 30;
            TotalFrames = dto.totalFrames;
            PositionTexturePath = dto.positionTexturePath;
            NormalTexturePath = dto.normalTexturePath;
            Clips = dto.clips ?? Array.Empty<VatClipMetadata>();
        }

        public bool TryGetClip(string clipName, out VatClipMetadata clip, out int clipIndex)
        {
            if (Clips != null)
            {
                for (int i = 0; i < Clips.Length; i++)
                {
                    if (string.Equals(Clips[i].clipName, clipName, StringComparison.OrdinalIgnoreCase))
                    {
                        clip = Clips[i];
                        clipIndex = i;
                        return true;
                    }
                }
            }
            clip = default;
            clipIndex = -1;
            return false;
        }

        public Vector4 GetClipParams(int clipIndex, float normalizedTime)
        {
            if (Clips == null || Clips.Length == 0)
                return new Vector4(0f, 1f, 0f, 1f);
            int idx = Mathf.Clamp(clipIndex, 0, Clips.Length - 1);
            var c = Clips[idx];
            return new Vector4(c.startFrame, Mathf.Max(1, c.frameCount), normalizedTime, c.looping ? 1f : 0f);
        }

        public Vector3 DecodePosition(Color encoded)
        {
            return new Vector3(
                Mathf.Lerp(BoundsMin.x, BoundsMax.x, encoded.r),
                Mathf.Lerp(BoundsMin.y, BoundsMax.y, encoded.g),
                Mathf.Lerp(BoundsMin.z, BoundsMax.z, encoded.b));
        }

        public Vector3 DecodeNormal(Color encoded)
        {
            Vector3 n = new Vector3(encoded.r * 2f - 1f, encoded.g * 2f - 1f, encoded.b * 2f - 1f);
            return n.sqrMagnitude > 1e-6f ? n.normalized : Vector3.up;
        }

        public void ApplyToMaterial(Material mat)
        {
            if (mat == null) return;
            if (PositionTexture != null && mat.HasProperty("_VatPosTex"))
                mat.SetTexture("_VatPosTex", PositionTexture);
            if (NormalTexture != null && mat.HasProperty("_VatNormTex"))
                mat.SetTexture("_VatNormTex", NormalTexture);
            if (mat.HasProperty("_VatBoundsMin"))
                mat.SetVector("_VatBoundsMin", new Vector4(BoundsMin.x, BoundsMin.y, BoundsMin.z, 0f));
            if (mat.HasProperty("_VatBoundsMax"))
                mat.SetVector("_VatBoundsMax", new Vector4(BoundsMax.x, BoundsMax.y, BoundsMax.z, 0f));
            if (mat.HasProperty("_VatTexSize"))
            {
                float w = Mathf.Max(1, TextureWidth);
                float h = Mathf.Max(1, TextureHeight);
                mat.SetVector("_VatTexSize", new Vector4(w, h, 1f / w, 1f / h));
            }
            if (Clips != null && Clips.Length > 0 && mat.HasProperty("_VatClipParams"))
            {
                mat.SetVector("_VatClipParams", GetClipParams(0, 0f));
            }
        }
    }
}
