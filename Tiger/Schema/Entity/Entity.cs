using System.Diagnostics;
using System.Numerics;
using Arithmic;
using Tiger.Exporters;

namespace Tiger.Schema.Entity;

public class Entity : Tag<SEntity>
{
    public TfxFeatureRenderer FeatureType = TfxFeatureRenderer.DynamicObjects;
    // Entity features, todo clean this up
    public EntitySkeleton? Skeleton { get; set; }
    public EntityRuntimeRig? RuntimeRig { get; private set; }
    public EntityModelParent? ModelParent { get; private set; }
    public EntityPhysicsModelParent? PhysicsModelParent { get; private set; }
    public EntityVariants? VariantMap { get; private set; }

    public EntityComponent? PatternAudio { get; private set; }
    public EntityComponent? PatternAudioUnnamed { get; private set; }
    public EntityComponent? CarriedWeapon { get; private set; }
    public EntityComponent? Attachments { get; private set; }
    public EntityComponent? EntityChildren { get; private set; }

    public List<EntitySequencer>? Sequences { get; private set; } // The Sequencer (tm) ?
    public List<EntityAnimations> Animations { get; set; }

    public EntityModel? Model => ModelParent?.GetModel();
    public EntityModel? PhysicsModel => PhysicsModelParent?.GetModel();

    public string? EntityName { get; set; } // Usually just the generic name (Ogre, Vandal, etc)
    public DestinyGenderDefinition Gender { get; set; } = DestinyGenderDefinition.None; // Only used for player armor

    public IEnumerable<FileHash> Components => _tag.EntityComponents.Select(GetReader(), r => r.Resource);
    private List<Entity> _cachedEntityChildren;
    private readonly List<(EntityModel Model, int Bone, Vector4 Translation, Vector4 Rotation, float Scale)> _childAttachments = new();
    private readonly List<Entity> _nestedChildHolders = new();
    private bool _loaded = false;
    public Entity(FileHash hash, bool shouldParse = true) : base(hash, shouldParse)
    {
        if (shouldParse)
            Load();
    }

    public void Load()
    {
        Deserialize();
        if (_tag.FileSize == 0)
            return;

        _loaded = true;
        foreach (FileHash? resourceHash in Components)
        {
            if (Strategy.IsD1() && resourceHash.GetReferenceHash() != 0x80800861)
                continue;

            EntityComponent resource = FileResourcer.Get().GetFile<EntityComponent>(resourceHash);
            switch (resource.TagData.Unk10.GetValue(resource.GetReader(), false))
            {
                case S80806D8A:  // Entity model
                    ModelParent = FileResourcer.Get().GetFile<EntityModelParent>(resource.Hash);
                    break;

                case S80806D5B:  // Entity physics model
                    PhysicsModelParent = FileResourcer.Get().GetFile<EntityPhysicsModelParent>(resource.Hash);
                    break;

                case S808081D5:
                case S808081DD:  // Entity skeleton FK
                    Skeleton = FileResourcer.Get().GetFile<EntitySkeleton>(resource.Hash);
                    break;

                case S80808B66:
                    RuntimeRig = FileResourcer.Get().GetFile<EntityRuntimeRig>(resource.Hash);
                    break;

                case S80803197: // todo? shadowkeep
                    PatternAudio = resource;
                    break;

                case S80802CF6: // todo? shadowkeep
                    PatternAudioUnnamed = resource;
                    break;

                case S80807C35: // Generic name
                    // we care more about the specific name so if the entity name is already assigned, dont assign this one
                    if (EntityName == null)
                    {
                        StringHash genericName = ((S80808018)resource.TagData.Unk18.GetValue(resource.GetReader())).Unk3C0.TagData.EntityName;
                        if (GlobalStrings.Get().GetString(genericName) != genericName)
                            EntityName = GlobalStrings.Get().GetString(genericName);
                    }
                    break;

                case S80805EDA: // Specific name
                    StringHash specificName = Strategy.CurrentStrategy != TigerStrategy.DESTINY1_RISE_OF_IRON ?
                        ((S80805EDB)resource.TagData.Unk18.GetValue(resource.GetReader())).Unk108.TagData.EntityName :
                        ((S80805EDB)resource.TagData.Unk18.GetValue(resource.GetReader())).EntityName;

                    // Don't assign a name if the name hash doesnt return an actual string (returns the name hash instead)
                    if (GlobalStrings.Get().GetString(specificName) != specificName)
                        EntityName = GlobalStrings.Get().GetString(specificName);
                    break;

                case S80809479:
                    if (Sequences is null)
                        Sequences = new();

                    Sequences.Add(new(resource.Hash));
                    break;

                case S80808412:
                    EntityChildren = resource;
                    break;

                case S808031E9:
                    CarriedWeapon = resource;
                    break;

                case S80802E74:
                    Attachments = resource;
                    break;

                case S80802613:
                    if (Animations is null)
                        Animations = new();

                    Animations.Add(new(resource.Hash));
                    break;

                case S80802AB4:
                    VariantMap = FileResourcer.Get().GetFile<EntityVariants>(resource.Hash);
                    break;

                default:
                    //Console.WriteLine($"{resource.TagData.Unk18.GetValue(resource.GetReader())}");
                    // throw new NotImplementedException($"Implement parsing for {resource.Resource._tag.Unk08}");
                    break;
            }
        }

        if (Sequences != null)
        {
            Animations ??= new();
            if (Animations.Count == 0)
                Animations.Add(new(new FileHash(FileHash.InvalidHash32)));

            Animations[0].Sequences = Sequences;
        }
    }

    /// <summary>
    /// Loads both the normal model and physics model into dynamic mesh parts
    /// </summary>
    /// <param name="detailLevel"></param>
    /// <param name="loadLevel"></param>
    /// <returns></returns>
    public List<DynamicMeshPart> Load(ExportDetailLevel detailLevel, LoadLevel loadLevel = LoadLevel.Default)
    {
        if (!_loaded)
            Load();

        var dynamicParts = new List<DynamicMeshPart>();
        if (Model != null)
            dynamicParts = dynamicParts.Concat(Model.Load(detailLevel, ModelParent, hasSkeleton: Skeleton != null, loadLevel: loadLevel)).ToList();

        if (PhysicsModel != null)
            dynamicParts = dynamicParts.Concat(PhysicsModel.Load(detailLevel, PhysicsModelParent, hasSkeleton: Skeleton != null, loadLevel: loadLevel)).ToList();

        return dynamicParts;
    }

    /// <summary>
    /// Loads only the normal model into dynamic mesh parts
    /// </summary>
    /// <param name="detailLevel"></param>
    /// <param name="loadLevel"></param>
    /// <returns></returns>
    public List<DynamicMeshPart> LoadModel(ExportDetailLevel detailLevel, LoadLevel loadLevel = LoadLevel.Default)
    {
        if (!_loaded)
            Load();

        var dynamicParts = new List<DynamicMeshPart>();
        if (Model != null)
            dynamicParts = dynamicParts.Concat(Model.Load(detailLevel, ModelParent, hasSkeleton: Skeleton != null, loadLevel: loadLevel)).ToList();

        return dynamicParts;
    }

    /// <summary>
    /// Loads only the physics model into dynamic mesh parts
    /// </summary>
    /// <param name="detailLevel"></param>
    /// <param name="loadLevel"></param>
    /// <returns></returns>
    public List<DynamicMeshPart> LoadPhysicsModel(ExportDetailLevel detailLevel, LoadLevel loadLevel = LoadLevel.Default)
    {
        if (!_loaded)
            Load();

        var dynamicParts = new List<DynamicMeshPart>();
        if (PhysicsModel != null)
            dynamicParts = dynamicParts.Concat(PhysicsModel.Load(detailLevel, PhysicsModelParent, hasSkeleton: Skeleton != null, loadLevel: loadLevel)).ToList();

        return dynamicParts;
    }

    public List<DynamicMeshPart> FilterPartsByState(List<DynamicMeshPart> parts)
    {
        return parts.Where(x =>
        {
            EntityPartStateParent? parent = x.IsPhysics ? PhysicsModelParent : ModelParent;
            return parent is null || parent.IsPartEnabled(x.GroupIndex);
        }).ToList();
    }

    public void SaveMaterialsFromParts(ExporterScene scene, List<DynamicMeshPart> dynamicParts)
    {
        foreach (DynamicMeshPart dynamicPart in dynamicParts)
        {
            if (dynamicPart.Material == null) continue;
            scene.Materials.Add(new ExportMaterial(dynamicPart.Material));
        }
    }

    public void SaveTexturePlates(string saveDirectory)
    {
        if (ModelParent is null)
            return;

        Directory.CreateDirectory($"{saveDirectory}/Textures/");
        var parentResource = (S80806D8F)ModelParent.TagData.Unk18.GetValue(ModelParent.GetReader());

        if (Strategy.CurrentStrategy >= TigerStrategy.DESTINY2_SHADOWKEEP_2601 && parentResource.TexturePlates is null)
            return;

        if (Strategy.IsD1() && (parentResource.TexturePlatesROI.Count == 0 || parentResource.TexturePlatesROI[0].TexturePlates is null))
            return;

        S80806E1C rsrc = Strategy.IsD1() ? parentResource.TexturePlatesROI[0].TexturePlates.TagData : parentResource.TexturePlates.TagData;

        int canvasScale = rsrc.GetPlateCanvasScale();
        rsrc.AlbedoPlate?.SavePlatedTexture($"{saveDirectory}/Textures/{Hash}_albedo", canvasScale);
        rsrc.NormalPlate?.SavePlatedTexture($"{saveDirectory}/Textures/{Hash}_normal", canvasScale);
        rsrc.GStackPlate?.SavePlatedTexture($"{saveDirectory}/Textures/{Hash}_gstack", canvasScale);
        rsrc.DyemapPlate?.SavePlatedTexture($"{saveDirectory}/Textures/{Hash}_dyemap", canvasScale);
    }

    private readonly object _lock = new();
    public bool HasGeometry()
    {
        lock (_lock)
        {
            if (!_loaded)
                Load();
        }

        return ModelParent != null;
    }

    private T? FindComponentData<T>() where T : struct
    {
        foreach (FileHash hash in Components)
        {
            EntityComponent component = FileResourcer.Get().GetFile<EntityComponent>(hash);
            using TigerReader reader = component.GetReader();
            if (component.TagData.Unk18.GetValue(reader, false) is T && component.TagData.Unk18.GetValue(reader) is T data)
                return data;
        }

        return null;
    }

    public List<S808081A9> GetWeaponPoints() => FindComponentData<S8080819D>() is { } points ? points.Points : new();

    public HashSet<uint> GetModelPermutationValues()
    {
        HashSet<uint> values = new();
        if (ModelParent?.TagData.Unk18.GetValue(ModelParent.GetReader()) is not S80806D8F model || model.Unk38 is null)
            return values;

        foreach (var row in model.Unk38)
        {
            foreach (var pair in row.Unk8)
            {
                if (pair.Value.Hash32 != 0x871AC0EA) // "default"
                    values.Add(pair.Value.Hash32);
            }
        }
        return values;
    }

    public HashSet<uint> GetLabels(Tag<S808097A2>? table, IReadOnlyDictionary<uint, uint>? state = null)
    {
        if (table?.TagData.Names is not { } names || FindComponentData<S80809775>() is not { BaseLabels: { } baseMask } component)
            return GetModelPermutationValues();

        HashSet<uint> labels = new();
        void AddMask(uint[] mask)
        {
            for (int i = 0; i < names.Count && i < mask.Length * 32; i++)
            {
                if ((mask[i / 32] >> (i % 32) & 1) != 0)
                    labels.Add(names[i].StringHash.Hash32);
            }
        }

        AddMask(baseMask);
        if (state is { Count: > 0 } && component.Variants is not null && component.VariantLabels is not null)
        {
            for (int i = 0; i < component.Variants.Count && i < component.VariantLabels.Count; i++)
            {
                var pairs = component.Variants[i].Unk8;
                if (pairs.Count > 0 && pairs.All(x => state.TryGetValue(x.SwitchKey.Hash32, out uint value) && value == x.Value.Hash32))
                    AddMask(component.VariantLabels[i].Labels);
            }
        }
        return labels;
    }

    // held weapon scale
    public float GetHeldScale(Entity holderEntity, IReadOnlyDictionary<uint, uint>? state = null)
    {
        if (PatternAudio?.GetUnk18() is not S8080356E holder || holder.HeldScales is null)
            return 1f;

        Tag<S808097A2>? table = holder.HeldScales
            .SelectMany(x => x.AnyOf.Concat(x.AllOf).Concat(x.NoneOf).Concat(x.NotAllOf))
            .Select(x => x.Table).FirstOrDefault(x => x is not null);

        return GetHeldScale(holderEntity.GetLabels(table, state));
    }

    public float GetHeldScale(HashSet<uint> holderValues)
    {
        if (PatternAudio?.GetUnk18() is not S8080356E holder || holder.HeldScales is null)
            return 1f;

        bool Has(S80809787 name) => holderValues.Contains(name.Name.Hash32);
        foreach (var entry in holder.HeldScales)
        {
            int mode = Strategy.IsD1() ? 1 : entry.Mode;

            bool matches = mode > 1 ||
                ((entry.AnyOf.Count == 0 || entry.AnyOf.Any(Has)) &&
                 (entry.NoneOf.Count == 0 || !entry.NoneOf.Any(Has)) &&
                 (mode == 0 || ((entry.AllOf.Count == 0 || entry.AllOf.All(Has)) &&
                 (entry.NotAllOf.Count == 0 || !entry.NotAllOf.All(Has)))));

            if (matches)
                return entry.Scale;
        }
        return holder.HeldScaleBase > 0 ? holder.HeldScaleBase : 1f;
    }

    public static List<S808081A9> MergeWeaponPoints(IEnumerable<Entity> parts)
    {
        List<(FileHash Hash, List<S808081A9> Points)> found = new();
        foreach (Entity part in parts)
        {
            try
            {
                var points = part.GetWeaponPoints();
                if (points.Count > 0)
                    found.Add((part.Hash, points));
            }
            catch (Exception e)
            {
                Log.Warning($"Couldnt read the weapon points of {part.Hash}: {e.Message}");
            }
        }

        HashSet<uint> names = new();
        List<S808081A9> merged = new();
        foreach (var (_, points) in found.OrderByDescending(x => x.Points.Count).ThenBy(x => x.Hash.Hash32))
        {
            foreach (S808081A9 point in points)
            {
                if (names.Add(point.Name.Hash32))
                    merged.Add(point);
            }
        }
        return merged;
    }
    public S8080263C? GetAnimationGraph() => FindComponentData<S8080263C>();

    public Tiger.Schema.Activity.S80805FB7? GetCinematic() => FindComponentData<Tiger.Schema.Activity.S80805FB7>();

    public Entity EnsureLoaded()
    {
        lock (_lock)
        {
            if (!_loaded)
                Load();
        }

        return this;
    }

    public List<Entity> GetEntityChildren()
    {
        lock (_lock)
        {
            if (!_loaded)
            {
                Load();
            }
        }

        if (_cachedEntityChildren is not null)
        {
            foreach (var (model, bone, trans, rot, scale) in _childAttachments)
            {
                model.BoneAttachIndex = bone;
                model.TranslationOffset = trans;
                model.RotationOffset = rot;
                model.ScaleOffset = scale;
            }
            foreach (Entity nested in _nestedChildHolders)
                nested.GetEntityChildren();

            return _cachedEntityChildren;
        }

        _childAttachments.Clear();
        _nestedChildHolders.Clear();
        void Attach(EntityModel model, int bone, Vector4 trans, Vector4 rot, float scale = 1f)
        {
            model.BoneAttachIndex = bone;
            model.TranslationOffset = trans;
            model.RotationOffset = rot;
            model.ScaleOffset = scale;
            _childAttachments.Add((model, bone, trans, rot, scale));
        }

        List<Entity> entities = new();
        if (CarriedWeapon is not null)
        {
            var weaponEntry = (S808031EA)CarriedWeapon.GetUnk18();
            Log.Debug($"CarriedWeapon {CarriedWeapon.Hash} ({weaponEntry.Unk1C0.Count} entries)");

            var offsetTrans = Vector4.Zero;
            var offsetRot = Vector4.Quaternion;
            int boneAttachIndex = -1;
            if (weaponEntry.Unk220.Any())
            {
                //Debug.Assert(weaponEntry.Unk220.Count == 1);

                var offset = weaponEntry.Unk220[0];
                var parentBone = offset.ParentBoneIndex;
                if (parentBone is not -1 && Skeleton is not null)
                {
                    var nodes = Skeleton.GetBoneNodes();
                    if (nodes.Count >= parentBone)
                    {
                        offsetTrans = new(nodes[parentBone].DefaultObjectSpaceTransform.Translation);
                        offsetRot = nodes[parentBone].DefaultObjectSpaceTransform.QuaternionRotation;
                        boneAttachIndex = parentBone;

                        Quaternion newRot = offsetRot.ToQuat() * offset.Rotation.ToQuat();

                        System.Numerics.Vector3 boneOffset = System.Numerics.Vector3.Transform(
                            new System.Numerics.Vector3(offset.Translation.X, offset.Translation.Y, offset.Translation.Z), offsetRot.ToQuat());
                        offsetTrans += new Vector4(boneOffset.X, boneOffset.Y, boneOffset.Z);
                        offsetRot = new Vector4(newRot.X, newRot.Y, newRot.Z, newRot.W);

                        //Log.Debug($"{GlobalStrings.Get().GetString(nodes[parentBone].Hash)}: {offsetTrans} : {offsetRot}");
                    }
                }
            }

            if (weaponEntry.Unk1C0.Any())
            {
                foreach (var entry in weaponEntry.Unk1C0.Select(x => x.Unk30))
                {
                    foreach (var entity in entry.Select(x => x.Entity))
                    {
                        if (entity is null || entities.Contains(entity))
                            continue;

                        entities.Add(entity);

                        entity.Load();
                        if (entity.ModelParent is not null && entity.Model is not null)
                            Attach(entity.Model, boneAttachIndex, offsetTrans, offsetRot, entity.GetHeldScale(this));
                    }
                }
            }

            if (Strategy.IsD1()) // ??
            {
                foreach (var entry in weaponEntry.UnkE8)
                {
                    if (entry.Entity is null || entities.Contains(entry.Entity))
                        continue;

                    entities.Add(entry.Entity);

                    entry.Entity.Load();
                    if (entry.Entity.ModelParent is not null && entry.Entity.Model is not null)
                        Attach(entry.Entity.Model, boneAttachIndex, offsetTrans, offsetRot, entry.Entity.GetHeldScale(this));
                }
            }
        }

        if (Attachments is not null)
        {
            var attachmentEntry = (S80802C28)Attachments.GetUnk18();
            Log.Debug($"Attachments {Attachments.Hash} ({attachmentEntry.Unk1D8.Count} entries)");

            foreach (var entry in attachmentEntry.Unk1D8)
            {
                if (entry.Entity is null || entities.Contains(entry.Entity))
                    continue;

                if (!entry.Transform.Any())
                    continue;

                Debug.Assert(entry.Transform.Count == 1);

                var offsetTrans = Vector4.Zero;
                var offsetRot = Vector4.Quaternion;

                var offset = entry.Transform[0];
                var parentBone = offset.ParentBoneIndex;
                if (parentBone is not -1 && Skeleton is not null)
                {
                    var nodes = Skeleton.GetBoneNodes();
                    if (nodes.Count >= parentBone)
                    {
                        offsetTrans = new(nodes[parentBone].DefaultObjectSpaceTransform.Translation);
                        offsetRot = nodes[parentBone].DefaultObjectSpaceTransform.QuaternionRotation;

                        Quaternion newRot = offsetRot.ToQuat() * offset.Rotation.ToQuat();

                        System.Numerics.Vector3 boneOffset = System.Numerics.Vector3.Transform(
                            new System.Numerics.Vector3(offset.Translation.X, offset.Translation.Y, offset.Translation.Z), offsetRot.ToQuat());
                        offsetTrans += new Vector4(boneOffset.X, boneOffset.Y, boneOffset.Z);
                        offsetRot = new Vector4(newRot.X, newRot.Y, newRot.Z, newRot.W);

                        //Log.Debug($"{entry.Entity.Hash}, {GlobalStrings.Get().GetString(nodes[parentBone].Hash)}: {offsetTrans} : {Vector4.QuaternionToEulerAngles(offsetRot)}");
                    }
                }

                entry.Entity.Load();
                if (entry.Entity.ModelParent is not null && entry.Entity.Model is not null)
                    Attach(entry.Entity.Model, parentBone, offsetTrans, offsetRot);

                entities.Add(entry.Entity);
            }
        }

        if (Sequences is not null)
        {
            foreach (var sequence in Sequences)
            {
                entities.AddRange(sequence.GetSequencerEntities());
            }
        }

        if (EntityChildren is not null && EntityChildren.GetUnk18() is S8080840E children)
        {
            foreach (S8080841B entry in children.Unk88)
            {
                foreach (S8080841D entry2 in entry.Unk08)
                {
                    if (entry2.Entity is null)
                        continue;

                    Entity entity = FileResourcer.Get().GetFile<Entity>(entry2.Entity.Hash);
                    if (entity.HasGeometry())
                    {
                        entities.Add(entity);
                        //Just in case
                        _nestedChildHolders.Add(entity);
                        foreach (Entity child in entity.GetEntityChildren())
                            entities.Add(child);
                    }
                }
            }
        }

        _cachedEntityChildren = entities;
        return entities;
    }

    public static void Export(List<Entity> entities, string name, string? overridePath = null, EntitySkeleton overrideSkeleton = null, bool useAnimationSelection = true)
    {
        ConfigSubsystem config = ConfigSubsystem.Get();
        string sanitizedName = Helpers.SanitizeString(name);
        string savePath = (overridePath is null ? config.GetExportSavePath() : overridePath) + $"/{sanitizedName}";

        Log.Verbose($"Exporting entity model name: {sanitizedName}");

        foreach (Entity entity in entities)
        {
            var scene = Tiger.Exporters.Exporter.Get().CreateScene(entity.Hash, ExportType.Entities);
            scene.UseAnimationSelection = useAnimationSelection;
            if (entity == entities[0])
                scene.MeshName = sanitizedName;
            else
                scene.Parent = sanitizedName;

            if (entity != entities[0] && entity.Model is not null && entity.Model.BoneAttachIndex != -1)
            {
                List<BoneNode>? parentBones = (overrideSkeleton ?? entities[0].Skeleton)?.GetBoneNodes();
                if (parentBones is not null && entity.Model.BoneAttachIndex < parentBones.Count)
                    scene.AttachmentBone = parentBones[entity.Model.BoneAttachIndex].HashString;

                entity.Model.ScaleOffset = entity.GetHeldScale(entities[0], entities[0].ModelParent?.AppliedState);
            }

            if (entity.Skeleton == null && overrideSkeleton != null)
                entity.Skeleton = overrideSkeleton;

            List<DynamicMeshPart> dynamicParts = entity.FilterPartsByState(entity.Load(ExportDetailLevel.MostDetailed));

            List<BoneNode> boneNodes = overrideSkeleton != null ? overrideSkeleton.GetBoneNodes() : new List<BoneNode>();
            if (entity.Skeleton != null && overrideSkeleton == null)
            {
                boneNodes = entity.Skeleton.GetBoneNodes();
            }
            scene.AddEntity(entity, dynamicParts, boneNodes);
            entity.SaveMaterialsFromParts(scene, dynamicParts);
            entity.SaveTexturePlates(savePath);

            Tiger.Exporters.Exporter.Get().Export(savePath ?? null); // 'temp' fix for file in-use crash
        }

        //if (exportType == ExportTypeFlag.Full)
        //{
        //    if (config.GetUnrealInteropEnabled())
        //    {
        //        AutomatedExporter.SaveInteropUnrealPythonFile(savePath, name, AutomatedExporter.ImportType.Entity, config.GetOutputTextureFormat());
        //    }
        //}

        //Tiger.Exporters.Exporter.Get().Export(savePath ?? null);
        Log.Info($"Exported entity model {sanitizedName} to {savePath.Replace('\\', '/')}/");
    }
}
