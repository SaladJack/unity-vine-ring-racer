using System.Runtime.InteropServices;
using Unity.Mathematics;
using UnityEngine;

namespace CyberCity.Core
{
    /// <summary>
    /// 96-byte blittable GPU instance record shared 1:1 with CyberCityGpuCull.compute
    /// and CyberCityGpuInstanced.shader (16-byte aligned for Vulkan/GLSL std430).
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct GpuInstanceData
    {
        public float4x4 ObjectToWorld; // 64 bytes (column-major TRS including non-uniform scale)
        public float4 ColorTint;       // 16 bytes (rgba base color multiplier)
        public float4 BoundsSphere;    // 16 bytes (xyz = world sphere center, w = radius)
    }

    /// <summary>
    /// 128-byte blittable GPU VAT pedestrian instance record shared 1:1 with
    /// CyberCityGpuCull.compute and PedestrianVAT.shader (_CYBERCITY_GPU_INDIRECT).
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct GpuPedestrianInstance
    {
        public float4x4 ObjectToWorld; // 64 bytes (column-major TRS)
        public float4 VatClipParams;   // 16 bytes (x=startFrame, y=frameCount, z=normTime, w=looping)
        public float4 ColorTint;       // 16 bytes
        public float4 EmissiveTint;    // 16 bytes
        public float4 BoundsSphere;    // 16 bytes (xyz = world sphere center, w = radius)
    }

    /// <summary>Shared layout constants for Unity 6 Graphics.RenderMeshIndirect buffers.</summary>
    public static class CyberCityGpuLayout
    {
        public const int GpuInstanceStride = 96;
        public const int GpuPedestrianStride = 128;
        public const int IndirectArgsUintsPerCommand = 5;
        public const int IndirectArgsStride = IndirectArgsUintsPerCommand * sizeof(uint); // 20 bytes

        public const string GpuCullKernelClear = "CSClearArgs";
        public const string GpuCullKernelInstances = "CSCullInstances";
        public const string GpuCullKernelPedestrians = "CSCullPedestrians";

        public static void WriteSubMeshIndirectArgs(uint[] target, int argIndex, Mesh mesh, int subMesh)
        {
            int o = argIndex * IndirectArgsUintsPerCommand;
            target[o + 0] = mesh.GetIndexCount(subMesh);
            target[o + 1] = 0u; // instanceCount (cleared & atomically incremented on GPU)
            target[o + 2] = mesh.GetIndexStart(subMesh);
            target[o + 3] = mesh.GetBaseVertex(subMesh);
            target[o + 4] = 0u; // startInstanceLocation
        }
    }
}
