using CyberCity.Core;
using UnityEngine;

namespace CyberCity.Unity
{
    /// <summary>
    /// Central asset catalog saved at Assets/Resources/CyberCity/CyberCityAssetCatalog.asset.
    /// Holds references to all Blender-authored CyberCity environment prefabs, vehicle LOD0/LOD1 meshes,
    /// pedestrian VAT mesh/material/config, and emissive traffic signal materials.
    /// </summary>
    [CreateAssetMenu(menuName = "CyberCity/Asset Catalog", fileName = "CyberCityAssetCatalog")]
    public sealed class CyberCityAssetCatalog : ScriptableObject
    {
        public GameObject CityEnvironmentPrefab;

        public Mesh[] VehicleLod0Meshes = new Mesh[4];
        public Mesh[] VehicleLod1Meshes = new Mesh[4];
        public Material[] VehicleBodyMaterials = new Material[4];
        public Material VehicleTrimMaterial;
        public Material VehicleHeadlightMaterial;
        public Material VehicleTaillightMaterial;

        public Mesh PedestrianVatMesh;
        public Material PedestrianVatMaterial;
        public VatAnimationConfig PedestrianVatConfig;

        public Mesh TrafficLampMesh;
        public Material SignalRedMat;
        public Material SignalYellowMat;
        public Material SignalGreenMat;
        public Material CrosswalkWalkMat;
        public Material CrosswalkStopMat;

        [Header("GPU-Driven Rendering")]
        public ComputeShader GpuCullCompute;
        public Shader GpuInstancedShader;
    }
}
