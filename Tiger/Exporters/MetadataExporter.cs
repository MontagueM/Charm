using System.Collections.Concurrent;
using Arithmic;
using Newtonsoft.Json;
using Tiger.Schema;
using Tiger.Schema.Animation;
using Tiger.Schema.Entity;

namespace Tiger.Exporters;

public enum MetadataGame
{
    DESTINY = 0,
    MARATHON = 1
}

// TODO: Clean this up
public class MetadataExporter : AbstractExporter
{
    public override void Export(Exporter.ExportEventArgs args)
    {
        Parallel.ForEach(args.Scenes, scene =>
        {
            try
            {
                MetadataScene metadataScene = new(scene, args);
                metadataScene.WriteToFile(args);
            }
            catch (Exception e)
            {
                Log.Error($"Failed to write metadata for scene {scene.Name}: {e}");
            }
        });
    }
}

class MetadataScene
{
    private ConfigSubsystem _charmConfig = ConfigSubsystem.Get();
    private readonly ConcurrentDictionary<string, dynamic> _config = new();
    private readonly ExportType _exportType;
    private readonly DataExportType _dataExportType;
    private readonly string _sceneName;

    public MetadataScene(ExporterScene scene, Exporter.ExportEventArgs args)
    {
        ConcurrentDictionary<string, JsonPart> parts = new();
        _config.TryAdd("Parts", parts);
        ConcurrentDictionary<string, ConcurrentBag<JsonInstance>> instances = new();
        _config.TryAdd("Instances", instances);
        ConcurrentDictionary<string, ConcurrentBag<string>> terrainDyemaps = new();
        _config.TryAdd("TerrainDyemaps", terrainDyemaps);

        _exportType = scene.Type;
        _dataExportType = scene.DataType;
        SetType(_exportType, _dataExportType);
        _sceneName = scene.Name;
        SetMeshName(scene.MeshName ?? scene.Name);

        if (scene.Parent is not null)
            _config["Parent"] = scene.Parent;

        if (scene.AttachmentBone is not null)
            _config["AttachmentBone"] = scene.AttachmentBone;

        _config.TryAdd("Game", MetadataGame.DESTINY);
        _config["UnifiedAssets"] = _charmConfig.GetSingleFolderMapAssetsEnabled();
        if (scene.UseCombinedFbx)
            _config["CombinedFbx"] = true; // all the statics are in Models/Statics/{MeshName}.fbx

        if (_charmConfig.GetSingleFolderMapAssetsEnabled() && scene.DataType == DataExportType.Map)
        {
            _config["AssetsPath"] = Path.Join(_charmConfig.GetExportSavePath(), $"Maps/Assets/").Replace("\\", "/");
        }
        else
        {
            if (args.AggregateOutput)
                _config["AssetsPath"] = args.OutputDirectory.Replace("\\", "/");
            else
                _config["AssetsPath"] = (scene.DataType == DataExportType.Map ? args.OutputDirectory : Path.Join(args.OutputDirectory, scene.Name)).Replace("\\", "/");
        }

        foreach (ExporterMesh mesh in scene.StaticMeshes)
        {
            foreach (ExporterPart part in mesh.Parts)
            {
                AddPart(part, part.Name);
            }
        }

        foreach (ExporterMesh mesh in scene.TerrainMeshes)
        {
            foreach (ExporterPart part in mesh.Parts)
            {
                AddPart(part, part.Name);
            }
        }

        foreach (KeyValuePair<string, List<Transform>> meshInstanced in scene.StaticMeshInstances)
        {
            AddInstanced(meshInstanced.Key, meshInstanced.Value);
        }
        foreach (KeyValuePair<string, List<Transform>> meshInstanced in scene.EntityInstances)
        {
            AddInstanced(meshInstanced.Key, meshInstanced.Value);
        }

        foreach (ExporterEntity entityMesh in scene.Entities)
        {
            foreach (ExporterPart part in entityMesh.Mesh.Parts)
            {
                AddPart(part, part.Name, new MapTransform()
                {
                    Translation = entityMesh.TranslationOffset,
                    Rotation = entityMesh.RotationOffset
                }, entityMesh.AttachmentBoneIndex, entityMesh.ScaleOffset);
            }
        }

        AddWeaponPoints(scene);

        foreach (KeyValuePair<string, List<FileHash>> dyemaps in scene.TerrainDyemaps)
        {
            foreach (FileHash dyemap in dyemaps.Value)
                AddTerrainDyemap(dyemaps.Key, dyemap);
        }
    }

    public void AddPart(ExporterPart part, string partName, MapTransform? offset = null, int attachmentBoneIndex = -1, float scaleOffset = 1f)
    {
        if (!_config["Parts"].ContainsKey(part.SubName))
        {
            var meshPart = part.MeshPart;
            var jsonPart = new JsonPart
            {
                TranslationOffset = new float[] { 0, 0, 0 },
                RotationOffset = new float[] { 0, 0, 0, 1 },
                PartMaterials = new Dictionary<string, string>()
            };

            if (meshPart is not null)
                jsonPart.Misc = new()
                {
                    VertexScale = meshPart.VertexScale.ToFloatArray(),
                    VertexOffset = meshPart.VertexOffset.ToFloatArray(),
                };

            if (offset is not null)
            {
                var trans = offset.Value.Translation;
                var rot = offset.Value.Rotation;
                jsonPart.TranslationOffset = new float[] { trans.X, trans.Y, trans.Z };
                jsonPart.RotationOffset = new float[] { rot.X, rot.Y, rot.Z, rot.W };
            }

            if (attachmentBoneIndex != -1)
                jsonPart.AttachmentBoneIndex = attachmentBoneIndex;

            if (scaleOffset != 1f)
                jsonPart.ScaleOffset = scaleOffset;

            _config["Parts"][part.SubName] = jsonPart;
        }

        _config["Parts"][part.SubName].PartMaterials[partName] = part.Material?.Hash ?? "";
    }

    private void AddWeaponPoints(ExporterScene scene)
    {
        if (scene.OverrideSkeleton == null || scene.WeaponAnimationEntity == null)
            return;

        try
        {
            var points = FbxExporter.GetWeaponPoints(scene);
            if (points == null)
                return;

            var bones = scene.OverrideSkeleton.BoneNodes;

            var rig = scene.WeaponAnimationEntity?.Skeleton;
            int first = rig != null ? AnimationSkinning.WeaponFirstBone(rig, scene.OverrideSkeleton) : -1;
            var rigBones = rig?.BoneNodes;

            List<JsonWeaponPoint> json = new();
            foreach (var point in points)
            {
                if (point.Bone < 0 || point.Bone >= bones.Count)
                    continue;

                string hex = point.Name.Hash32.ToString("X8");
                string name = GlobalStrings.Get().GetString(point.Name);
                name = string.IsNullOrEmpty(name) || (name.Length <= 8 && name.All(Uri.IsHexDigit)) ? hex : name;

                var entry = new JsonWeaponPoint
                {
                    Name = name,
                    Hash = point.Name.Hash32,
                    Bone = bones[point.Bone].HashString,
                    BoneIndex = point.Bone,
                    Translation = new[] { point.Translation.X, point.Translation.Y, point.Translation.Z },
                    Rotation = new[] { point.Rotation.X, point.Rotation.Y, point.Rotation.Z, point.Rotation.W },
                };

                if (rigBones != null && first + point.Bone < rigBones.Count)
                {
                    var bind = RigBindPoint(rigBones[first + point.Bone], point);
                    entry.RigBone = rigBones[first + point.Bone].HashString;
                    entry.RigBoneHead = new[] { rigBones[first + point.Bone].DefaultObjectSpaceTransform.Translation.X, rigBones[first + point.Bone].DefaultObjectSpaceTransform.Translation.Y, rigBones[first + point.Bone].DefaultObjectSpaceTransform.Translation.Z };
                    entry.BindTranslation = new[] { bind.Translation.X, bind.Translation.Y, bind.Translation.Z };
                    entry.BindRotation = new[] { bind.Rotation.X, bind.Rotation.Y, bind.Rotation.Z, bind.Rotation.W };
                }

                json.Add(entry);
            }

            if (json.Count > 0)
                _config["WeaponPoints"] = json;
        }
        catch (Exception e)
        {
            Log.Warning($"Couldnt export the weapon points for {scene.Name}: {e.Message}");
        }
    }

    public void SetType(ExportType type, DataExportType datatype)
    {
        _config["Type"] = type.ToString();
        _config["ExportType"] = datatype.ToString();
    }

    public void SetMeshName(string meshName)
    {
        _config["MeshName"] = meshName;
    }

    public void SetUnrealInteropPath(string interopPath)
    {
        _config["UnrealInteropPath"] = new string(interopPath.Split("\\Content").Last().ToArray()).TrimStart('\\');
        if (_config["UnrealInteropPath"] == "")
        {
            _config["UnrealInteropPath"] = "Content";
        }
    }

    public void AddInstanced(string meshHash, List<Transform> transforms)
    {
        if (!_config["Instances"].ContainsKey(meshHash))
        {
            _config["Instances"][meshHash] = new ConcurrentBag<JsonInstance>();
        }
        foreach (Transform transform in transforms)
        {
            _config["Instances"][meshHash].Add(new JsonInstance
            {
                Translation = new[] { transform.Position.X, transform.Position.Y, transform.Position.Z },
                Rotation = new[] { transform.Quaternion.X, transform.Quaternion.Y, transform.Quaternion.Z, transform.Quaternion.W },
                Scale = new[] { transform.Scale.X, transform.Scale.Y, transform.Scale.Z },
                Order = transform.Order
            });
        }
    }

    // TODO: Maybe remove?
    public void AddTerrainDyemap(string modelHash, FileHash dyemapHash)
    {
        if (!_config["TerrainDyemaps"].ContainsKey(modelHash))
        {
            _config["TerrainDyemaps"][modelHash] = new ConcurrentBag<string>();
        }
        _config["TerrainDyemaps"][modelHash].Add(dyemapHash);
    }

    public void WriteToFile(Exporter.ExportEventArgs args)
    {
        string path = args.OutputDirectory;

        if (_config["Instances"].Count == 0
            && _config["Parts"].Count == 0)
            return; //Dont export if theres nothing in the cfg (this is kind of a mess though)

        if (!args.AggregateOutput)
        {
            if (_dataExportType is DataExportType.Individual)
            {
                path = Path.Join(path, _sceneName);
            }
            else if (_dataExportType is DataExportType.Map)
            {
                path = Path.Join(path, "Maps");
            }
            //else if (_exportType is ExportType.StaticInMap or ExportType.EntityInMap)
            //{
            //    return;
            //}
        }

        string s = JsonConvert.SerializeObject(_config, Formatting.Indented);
        if (_config.ContainsKey("MeshName"))
            File.WriteAllText($"{path}/{_config["MeshName"]}_info.cfg", s);
        else
            File.WriteAllText($"{path}/info.cfg", s);
    }

    public struct JsonPart
    {
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public int? AttachmentBoneIndex;
        public float[] TranslationOffset;
        public float[] RotationOffset;  // Quaternion

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public float? ScaleOffset;
        public JsonMisc Misc;
        public Dictionary<string, string> PartMaterials;
    }

    private static RigTransform RigBindPoint(BoneNode bone, S808081A9 point)
    {
        var rotation = new System.Numerics.Quaternion(point.Rotation.X, point.Rotation.Y, point.Rotation.Z, point.Rotation.W);
        var local = new RigTransform(System.Numerics.Quaternion.Normalize(rotation), new System.Numerics.Vector3(point.Translation.X, point.Translation.Y, point.Translation.Z), 1);
        return RigTransform.Compose(RigTransform.FromObjectSpace(bone.DefaultObjectSpaceTransform), local);
    }

    public struct JsonWeaponPoint
    {
        public string Name;
        public uint Hash;
        public string Bone;
        public int BoneIndex;
        public float[] Translation;
        public float[] Rotation;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public string RigBone;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public float[] RigBoneHead;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public float[] BindTranslation;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public float[] BindRotation;
    }

    public struct JsonInstance
    {
        public float[] Translation;
        public float[] Rotation;  // Quaternion
        public float[] Scale;
        public float Order;
    }

    public struct JsonMisc
    {
        public float[] VertexScale;
        public float[] VertexOffset;
    }
}
