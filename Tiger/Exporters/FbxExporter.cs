using System.Diagnostics;
using Arithmic;
using Internal.Fbx;
using Tiger.Schema;
using Tiger.Schema.Activity;
using Tiger.Schema.Animation;
using Tiger.Schema.Entity;

namespace Tiger.Exporters;

// TODO: Clean this up
public class FbxExporter : AbstractExporter
{
    private readonly FbxManager _manager = FbxManager.Create();
    private ConfigSubsystem _config => ConfigSubsystem.Get();

    /// <summary>
    /// Must be single-threaded
    /// </summary>
    public override void Export(Exporter.ExportEventArgs args)
    {
        foreach (ExporterScene scene in args.Scenes)
        {
            try
            {
                ExportSceneData(args, scene);
            }
            catch (Exception e)
            {
                Log.Error($"Failed to export scene {scene.Name}: {e}");
            }
        }
    }

    private void ExportSceneData(Exporter.ExportEventArgs args, ExporterScene scene)
    {

        FbxScene fbxScene = FbxScene.Create(_manager, scene.Name);
        string outputDirectory = args.OutputDirectory;
        string modelSubDirectory = $"Models/{scene.Type.ToString()}";

        switch (scene.DataType)
        {
            case DataExportType.Map:
                if (_config.GetSingleFolderMapAssetsEnabled())
                    outputDirectory = Path.Join($"{_config.GetExportSavePath()}/Maps/Assets", modelSubDirectory);
                else
                    outputDirectory = Path.Join(outputDirectory, modelSubDirectory);
                break;
            default:
                outputDirectory = Path.Join(outputDirectory, scene.Name);
                break;
        }

        if (scene.Type is ExportType.API or ExportType.D1API or ExportType.Emote)
        {
            if (args.AggregateOutput)
                outputDirectory = args.OutputDirectory;

            FbxScene apiScene = FbxScene.Create(_manager, scene.Name);

            List<FbxNode>? overrideSkele = scene.OverrideSkeleton != null ? AddSkeleton(apiScene, scene.OverrideSkeleton.GetBoneNodes()) : null;
            foreach (ExporterEntity entity in scene.Entities)
            {
                if (entity.Mesh.Parts.Count == 0)
                    continue;
                AddEntity(apiScene, entity, scene, overrideSkele);
            }

            bool weaponAnimations = overrideSkele != null && scene.WeaponAnimationEntity != null && _config.GetExportAnimations();
            string apiFbxPath = Path.Join(outputDirectory, scene.Name);
            if (weaponAnimations && scene.ExportAnimations)
                AddAnimationsFor(apiFbxPath, () => AddAnimations(apiScene, scene.WeaponAnimationEntity!, overrideSkele!, scene.UseAnimationSelection, scene.WeaponAnimationID, scene.OverrideSkeleton,
                    weaponPoints: GetWeaponPoints(scene), pointsSkeleton: scene.OverrideSkeleton));
            else if (scene.ExportAnimations && overrideSkele != null && scene.OverrideAnimationEntity != null && _config.GetExportAnimations())
                AddAnimationsFor(apiFbxPath, () => AddAnimations(apiScene, scene.OverrideAnimationEntity, overrideSkele, scene.UseAnimationSelection));

            ExportScene(apiScene, Path.Join(outputDirectory, scene.Name));

            if (weaponAnimations)
                ExportFirstPersonRig(scene, Path.Join(outputDirectory, $"{scene.Name}_FirstPerson"));

            return;
        }

        if (scene.Type == ExportType.Cinematic)
        {
            if (args.AggregateOutput)
                outputDirectory = args.OutputDirectory;

            ExportCinematic(scene, Path.Join(outputDirectory, scene.Name));
            return;
        }

        if (scene.UseCombinedFbx)
        {
            HashSet<string> added = new();
            foreach (ExporterMesh mesh in scene.StaticMeshes)
            {
                if (mesh.Parts.Count == 0 || !added.Add(mesh.Hash))
                    continue;

                AddMesh(fbxScene, mesh);
            }

            ExportScene(fbxScene, Path.Join(outputDirectory, scene.Name));
            return;
        }

        foreach (ExporterMesh mesh in scene.StaticMeshes)
        {
            if (mesh.Parts.Count == 0)
                continue;

            // this is dumb
            string savePath = scene.Type == ExportType.Statics
            && scene.DataType == DataExportType.Individual
            && args.AggregateOutput ? args.OutputDirectory : outputDirectory;

            FbxScene fbxIndivScene = FbxScene.Create(_manager, mesh.Hash);
            AddMesh(fbxIndivScene, mesh);
            ExportScene(fbxIndivScene, Path.Join(savePath, mesh.Hash));
        }

        foreach (ExporterEntity entity in scene.Entities)
        {
            if (entity.Mesh.Parts.Count == 0)
                continue;

            // this is dumb
            string savePath = scene.Type == ExportType.Entities
            && scene.DataType == DataExportType.Individual
            && args.AggregateOutput ? args.OutputDirectory : outputDirectory;

            string fileName = scene.MeshName ?? entity.Mesh.Hash;
            FbxScene fbxIndivScene = FbxScene.Create(_manager, fileName);
            _entityFbxPath = Path.Join(savePath, fileName);
            try
            {
                AddEntity(fbxIndivScene, entity, scene);
            }
            finally
            {
                _entityFbxPath = null;
            }
            ExportScene(fbxIndivScene, Path.Join(savePath, fileName));
        }

        foreach (ExporterMesh mesh in scene.TerrainMeshes)
        {
            if (mesh.ID != null)
                AddVertexAO(mesh, (ulong)mesh.ID);

            FbxScene fbxIndivScene = FbxScene.Create(_manager, $"{mesh.Hash}_{mesh.Index}");
            AddMesh(fbxIndivScene, mesh);
            ExportScene(fbxIndivScene, Path.Join(outputDirectory, $"{mesh.Hash}_{mesh.Index}"));
        }

        //foreach (var meshInstance in scene.ArrangedStaticMeshInstances)
        //{
        //    AddInstancedMesh(fbxScene, scene.StaticMeshes.First(s => s.Hash == meshInstance.Key).Parts, meshInstance.Value);
        //}

        //ExportScene(fbxScene, Path.Join(outputDirectory, scene.Name));

    }

    public void AddVertexAO(ExporterMesh mesh, ulong identifier)
    {
        if (!Exporter.Get().GetOrCreateGlobalScene().TryGetItem<SStaticAOResource>(out SStaticAOResource mapAOHash))
            return;

        Tag<SStaticAmbientOcclusion> mapAO = FileResourcer.Get().GetSchemaTag<SStaticAmbientOcclusion>(mapAOHash.MapAO);
        uint offset = mapAO.TagData.AO_1.Value.Mappings.First(x => x.Identifier == identifier).Offset;
        using TigerReader handle = mapAO.TagData.AO_1.Value.Buffer.GetReferenceReader();

        foreach (MeshPart? part in mesh.Parts.Select(x => x.MeshPart))
        {
            for (int i = 0; i < part.VertexIndices.Count; i++)
            {
                int index = (int)part.VertexIndices[i];
                handle.BaseStream.Seek(index + offset, SeekOrigin.Begin);
                byte value = handle.ReadByte();
                part.VertexAO.Add(new Vector4((byte)1, (byte)1, (byte)1, value));
            }
        }

    }

    private void ExportScene(FbxScene fbxScene, string outputPath)
    {
        SaveScene(fbxScene, outputPath);
        fbxScene.Clear();
        _restValues.Clear();
        _skeletonSources.Clear();
    }

    private void SaveScene(FbxScene fbxScene, string outputPath)
    {
        // Make directory for file
        string? directory = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
        {
            Directory.CreateDirectory(directory);
        }

        if (_manager.GetIOSettings() == null)
        {
            FbxIOSettings ios = FbxIOSettings.Create(_manager, FbxWrapperNative.IOSROOT);
            _manager.SetIOSettings(ios);
        }
        _manager.GetIOSettings().SetBoolProp(FbxWrapperNative.EXP_FBX_MATERIAL, true);
        _manager.GetIOSettings().SetBoolProp(FbxWrapperNative.EXP_FBX_TEXTURE, true);
        _manager.GetIOSettings().SetBoolProp(FbxWrapperNative.EXP_FBX_EMBEDDED, true);
        _manager.GetIOSettings().SetBoolProp(FbxWrapperNative.EXP_FBX_ANIMATION, true);
        _manager.GetIOSettings().SetBoolProp(FbxWrapperNative.EXP_FBX_GLOBAL_SETTINGS, true);
        var exporter = Internal.Fbx.FbxExporter.Create(_manager, "");
        exporter.Initialize(outputPath + ".fbx", -1);  // -1 == detect via extension ie binary not ascii, binary is more space efficient                                         
        if (fbxScene.GetRootNode().GetChildCount() > 0) // Only export if theres actually something to export
            exporter.Export(fbxScene);
        exporter.Destroy();
    }

    private void AddMesh(FbxScene fbxScene, ExporterMesh mesh)
    {
        foreach (ExporterPart part in mesh.Parts)
        {
            if (part.Material != null)
                AddPart(fbxScene, part);
        }
    }

    private void ExportFirstPersonRig(ExporterScene scene, string outputPath)
    {
        if (!scene.ExportAnimations)
            return;

        Entity rigEntity = scene.WeaponAnimationEntity!;
        if (rigEntity.Skeleton == null || rigEntity.RuntimeRig == null)
            return;

        int first;
        try
        {
            first = AnimationSkinning.WeaponFirstBone(rigEntity.Skeleton, scene.OverrideSkeleton);
        }
        catch (Exception e)
        {
            Log.Error($"Skipping first person rig export: {e.Message}");
            return;
        }

        List<BoneNode> rigBones = rigEntity.Skeleton.GetBoneNodes();
        List<BoneNode> weaponBones = scene.OverrideSkeleton.GetBoneNodes();
        Mat4[] toRigBind = new Mat4[weaponBones.Count];
        for (int i = 0; i < weaponBones.Count; i++)
        {
            toRigBind[i] = Mat4.Mul(
                Mat4.FromTransform(rigBones[first + i].DefaultObjectSpaceTransform),
                Mat4.FromTransform(weaponBones[i].DefaultInverseObjectSpaceTransform));
        }

        FbxScene rigScene = FbxScene.Create(_manager, $"{scene.Name}_FirstPerson");
        List<FbxNode> skeletonNodes = AddSkeleton(rigScene, rigBones);
        foreach (ExporterEntity entity in scene.Entities)
        {
            if (entity.Mesh.Parts.Count == 0)
                continue;
            AddEntity(rigScene, entity, scene, skeletonNodes, first, toRigBind);
        }

        AddAnimationsFor(outputPath, () => AddAnimations(rigScene, rigEntity, skeletonNodes, scene.UseAnimationSelection, scene.WeaponAnimationID, animPrefix: "fp",
            weaponPoints: GetWeaponPoints(scene), pointsSkeleton: scene.OverrideSkeleton));
        ExportScene(rigScene, outputPath);
    }

    private List<FbxNode> AddEntity(FbxScene fbxScene, ExporterEntity entity, ExporterScene scene, List<FbxNode>? overrideSkele = null, int boneOffset = 0, Mat4[]? toRigBind = null)
    {
        List<FbxNode> skeletonNodes;
        if (overrideSkele != null)
            skeletonNodes = overrideSkele;
        else if (entity.BoneNodes != null && entity.BoneNodes.Count > 0)
            skeletonNodes = AddSkeleton(fbxScene, entity.BoneNodes, entity.ActorName ?? "Armature");
        else if (scene.OverrideSkeleton != null)
            skeletonNodes = AddSkeleton(fbxScene, scene.OverrideSkeleton.GetBoneNodes());
        else
            skeletonNodes = new();

        foreach (ExporterPart part in entity.Mesh.Parts)
        {
            var dynamicMeshPart = part.MeshPart as DynamicMeshPart;

            FbxMesh fbxMesh = AddPart(fbxScene, part, true);
            if (toRigBind != null)
                MoveToRigBind(fbxMesh, dynamicMeshPart, toRigBind);

            if (dynamicMeshPart.VertexColourSlots.Count > 0 || dynamicMeshPart.GearDyeChangeColorIndex != 0xFF)
            {
                fbxMesh.AddSlotColours(dynamicMeshPart);
                fbxMesh.AddTexcoords1(part);
            }

            if (dynamicMeshPart.VertexWeights.Count > 0 && skeletonNodes.Count > 0)
            {
                Debug.Assert(dynamicMeshPart.VertexWeights.Count == dynamicMeshPart.VertexPositions.Count);
                AddWeightsToMesh(fbxMesh, dynamicMeshPart, skeletonNodes, boneOffset);
            }
            else if (scene.WeaponAnimationEntity != null && scene.OverrideSkeleton != null && skeletonNodes.Count > 0
                && part.Material?.EnumerateScopes().Contains(TfxScope.SKINNING) == true)
            {
                AddRigidWeightsToMesh(fbxMesh, dynamicMeshPart, skeletonNodes, scene.OverrideSkeleton.BoneNodes.Count, boneOffset);
            }
        }

        if (scene.ExportAnimations && overrideSkele == null && skeletonNodes.Count > 0 && _config.GetExportAnimations() && scene.DataType == DataExportType.Individual)
        {
            // todo, maybe add Entity directly to ExporterEntity so it doesnt get recreated here? Idk how that would effect memory usage tho
            Entity? animEntity = entity.Entity != null ? entity.Entity
                : entity.EntityHash != null
                ? FileResourcer.Get().GetFile<Entity>(entity.EntityHash) : null;

            if (animEntity?.Animations == null || animEntity.Animations.Count == 0)
                animEntity = scene.OverrideAnimationEntity;

            if (animEntity != null)
                AddAnimationsFor(_entityFbxPath, () => AddAnimations(fbxScene, animEntity, skeletonNodes, scene.UseAnimationSelection));
        }

        return skeletonNodes;
    }

    #region Cinematics

    private void ExportCinematic(ExporterScene scene, string outputPath)
    {
        CinematicExportData data = scene.Cinematic!;
        FbxScene cinematicScene = FbxScene.Create(_manager, scene.Name);

        FbxAnimLayer layer = FbxAnimationWriter.CreateLayer(cinematicScene, scene.Name, LayerType.Base, data.TotalFrames, Cinematic.FrameRate);
        foreach (ExporterEntity entity in scene.Entities)
        {
            try
            {
                var skeletonNodes = AddEntity(cinematicScene, entity, scene);
                if (skeletonNodes.Count == 0)
                    continue;

                AddCinematicAnimation(layer, entity, skeletonNodes, data);
                if (entity.ActorHash == CinematicExportData.CameraKey)
                    AddCinematicCamera(layer, skeletonNodes, data);
            }
            catch (Exception e)
            {
#if DEBUG
                throw;
#endif
                Log.Error($"Couldnt add cinematic actor {entity.ActorHash:X8} to the fbx: {e}");
            }
        }

        ExportScene(cinematicScene, outputPath);
    }

    private void AddCinematicAnimation(FbxAnimLayer layer, ExporterEntity actor, List<FbxNode> skeletonNodes, CinematicExportData data)
    {
        Entity? model = actor.Entity;
        if (model?.Skeleton == null || !data.Placements.TryGetValue(actor.ActorHash, out List<CinematicClipPlacement>? placements) || placements.Count == 0)
            return;

        var bones = model.Skeleton.BoneNodes;
        if (bones.Count != skeletonNodes.Count || skeletonNodes.Any(x => !_restValues.ContainsKey(x)))
        {
            Log.Error($"Cinematic actor {actor.ActorHash:X8} has {bones.Count} bones but {skeletonNodes.Count} fbx nodes");
            return;
        }

        Dictionary<EntityRuntimeRig, RigProgram> programs = new();
        int total = data.TotalFrames;

        var timeline = new FbxAnimationData { Name = actor.ActorHash.ToString("X8"), FrameCount = total, FrameRate = Cinematic.FrameRate, LayerType = LayerType.Base, Bones = new FbxBoneCurves[bones.Count] };
        for (int b = 0; b < bones.Count; b++)
        {
            float[] rest = _restValues[skeletonNodes[b]];
            timeline.Bones[b] = new FbxBoneCurves
            {
                BoneHash = bones[b].Hash.Hash32,
                TranslationX = Filled(total, rest[0]),
                TranslationY = Filled(total, rest[1]),
                TranslationZ = Filled(total, rest[2]),
                RotationX = Filled(total, rest[3]),
                RotationY = Filled(total, rest[4]),
                RotationZ = Filled(total, rest[5]),
                ScaleX = Filled(total, rest[6]),
                ScaleY = Filled(total, rest[7]),
                ScaleZ = Filled(total, rest[8]),
            };
        }

        bool[] covered = new bool[total];
        foreach (var placement in placements.OrderBy(x => x.StartFrame))
        {
            var clip = placement.Clip;
            try
            {
                EntityRuntimeRig? rig = placement.Rig ?? model.RuntimeRig;
                if (rig == null)
                {
                    Log.Warning($"Cinematic actor {actor.ActorHash:X8} has no rig to play clip {clip.Hash} on");
                    continue;
                }

                clip.LoadAnimation();
                if (!programs.TryGetValue(rig, out RigProgram? program))
                    programs[rig] = program = new RigProgram(rig, model.Skeleton);

                if (program.CompatibleControlCount(clip.TagData.RigComponents) == 0)
                {
                    Log.Warning($"Clip {clip.Hash} doesnt play on the rig of cinematic actor {actor.ActorHash:X8}");
                    continue;
                }

                FbxAnimationData clipData = clip.EvaluateForFbx(rig, model.Skeleton, clip.Hash.ToString(), clip.LayerType);
                CopyCinematicClip(timeline, clipData, placement, covered);
            }
            catch (Exception e)
            {
#if DEBUG
                throw;
#endif
                Log.Error($"Skipping clip {clip.Hash} of cinematic actor {actor.ActorHash:X8}: {e.Message}");
            }
        }

        if (actor.ActorHash != CinematicExportData.CameraKey && covered.Any(x => x) && covered.Any(x => !x))
        {
            for (int b = 0; b < bones.Count; b++)
            {
                if (bones[b].ParentNodeIndex != -1)
                    continue;

                for (int f = 0; f < total; f++)
                {
                    if (covered[f])
                        continue;

                    timeline.Bones[b].ScaleX[f] = timeline.Bones[b].ScaleY[f] = timeline.Bones[b].ScaleZ[f] = 0;
                }
            }
        }

        FbxAnimationWriter.WriteCurves(layer, skeletonNodes, timeline, reduce: true);
    }

    private static float[] Filled(int count, float value)
    {
        float[] values = new float[count];
        Array.Fill(values, value);
        return values;
    }

    private static float[][] CurveChannels(FbxBoneCurves c) => new[]
    {
        c.TranslationX, c.TranslationY, c.TranslationZ,
        c.RotationX, c.RotationY, c.RotationZ,
        c.ScaleX, c.ScaleY, c.ScaleZ
    };

    private static void CopyCinematicClip(FbxAnimationData timeline, FbxAnimationData clip, CinematicClipPlacement placement, bool[] covered)
    {
        int frames = Math.Min(placement.FrameCount, timeline.FrameCount - placement.StartFrame);
        if (frames <= 0 || clip.FrameCount <= 0)
            return;

        for (int b = 0; b < timeline.Bones.Length; b++)
        {
            float[][] to = CurveChannels(timeline.Bones[b]);
            float[][] from = CurveChannels(clip.Bones[b]);

            for (int channel = 0; channel < to.Length; channel++)
            {
                float shift = 0;
                if (channel is >= 3 and < 6 && placement.StartFrame > 0)
                    shift = 360f * MathF.Round((to[channel][placement.StartFrame - 1] - from[channel][Math.Min(placement.ClipStartFrame, clip.FrameCount - 1)]) / 360f);

                for (int f = 0; f < frames; f++)
                    to[channel][placement.StartFrame + f] = from[channel][Math.Min(placement.ClipStartFrame + f, clip.FrameCount - 1)] + shift;
            }
        }

        for (int f = 0; f < frames; f++)
            covered[placement.StartFrame + f] = true;
    }

    private void AddCinematicCamera(FbxAnimLayer layer, List<FbxNode> cameraSkeleton, CinematicExportData data)
    {
        double _defaultFocalLength = 35;

        float[] focal = data.FocalLength.Length == data.TotalFrames ? data.FocalLength : Enumerable.Repeat((float)_defaultFocalLength, data.TotalFrames).ToArray();

        var camera = FbxCamera.Create(_manager, "Camera");
        camera.SetApertureWidth(CinematicExporter.SensorWidth / 25.4); // in inches
        camera.SetApertureHeight(CinematicExporter.SensorHeight / 25.4);
        camera.FocalLength.Set(focal[0]);

        // todo? which bone the camera is on? using last atm
        var node = FbxNode.Create(_manager, "Camera");
        node.SetNodeAttribute(camera);
        cameraSkeleton[^1].AddChild(node);

        if (focal.Min() != focal.Max())
            FbxAnimationWriter.WriteScalar(camera.FocalLength, layer, focal, Cinematic.FrameRate, 0.01f);
    }

    #endregion

    private void AddAnimations(FbxScene fbxScene, Entity entity, List<FbxNode> overrideSkele, bool useSelection, TigerHash? weaponTag = null, EntitySkeleton? weaponSkeleton = null, string animPrefix = "",
        IReadOnlyList<S808081A9>? weaponPoints = null, EntitySkeleton? pointsSkeleton = null)
    {
        if (entity.Skeleton == null || entity.RuntimeRig == null || entity.Animations == null)
            return;

        HandIkSetup? hands = null;
        if (pointsSkeleton != null)
        {
            try
            {
                hands = HandIkSetup.Create(entity.Skeleton, pointsSkeleton, weaponPoints);
            }
            catch (Exception e)
            {
                Log.Warning($"Exporting without hand constraints: {e.Message}");
            }
        }

        if ((weaponSkeleton ?? entity.Skeleton).BoneNodes.Count != overrideSkele.Count)
            return;

        // animations with no matching control groups cant play
        var program = new RigProgram(entity.RuntimeRig, entity.Skeleton);

        WeaponLayerContext? layerContext = weaponTag != null ? WeaponLayerContext.Create(entity, weaponTag) : null;

        (Tiger.Schema.Animation.Animation Clip, int Row)? idleBase = null;
        if (layerContext != null && hands != null && _config.GetExportAdditiveAsDelta())
        {
            foreach (var entry in layerContext.Entries)
            {
                if (entry.Clip.TagData.LayerType == LayerType.Additive || !entry.Names.Any(x => string.Equals(x, "idle", StringComparison.OrdinalIgnoreCase)))
                    continue;

                entry.Clip.LoadAnimation();
                if (program.CompatibleControlCount(entry.Clip.TagData.RigComponents) == 0 || entry.Clip.TryReadHandConstraints() is not { Constraints.Count: > 0 })
                    continue;

                idleBase = (entry.Clip, entry.Row);

                break;
            }
        }

        int unplayable = 0;
        HashSet<FileHash> seen = new();
        List<(FileHash Hash, FbxAnimationData Data)> evaluated = new();
        foreach (EntityAnimations animations in entity.Animations)
        {
            animations.GetAllAnimations();

            Dictionary<FileHash, List<string>>? used = null;
            Dictionary<FileHash, List<string>>? names = null;
            if (weaponTag != null)
            {
                try
                {
                    used = animations.GetWeaponAnimations(weaponTag);
                    names = used;
                }
                catch (Exception e)
                {
                    Log.Debug($"Couldnt find the weapon animation selector, exporting all animations instead: {e.Message}");
                }
            }
            else
            {
                try
                {
                    names = animations.GetEntityAnimations();
                }
                catch (Exception e)
                {
                    Log.Debug($"Couldnt read the entity animation names: {e.Message}");
                }
            }

            foreach (var animation in animations.AnimationTags)
            {
                if (animation == null || (used != null && !used.ContainsKey(animation.Hash)) || (useSelection && AnimationExportSelection.IsExcluded(entity.Hash, animation.Hash)) || !seen.Add(animation.Hash))
                    continue;

                if (program != null && program.CompatibleControlCount(animation.TagData.RigComponents) == 0)
                {
                    unplayable++;
                    continue;
                }

                List<(int? Row, string? Name)> plays = new();
                if (layerContext != null)
                    plays.AddRange(layerContext.EntriesOf(animation.Hash).Select(x => ((int?)x.Row, x.Name)));

                if (plays.Count == 0)
                {
                    string? clipName = names != null && names.TryGetValue(animation.Hash, out var clipNames) && clipNames.Count > 0 ? clipNames[0] : null;
                    plays.Add((layerContext?.RowOf(animation.Hash), clipName));
                }

                foreach (var (row, playName) in plays)
                {
                    string name = animation.Hash.ToString();
                    if (playName != null)
                        name = plays.Count(x => x.Name == playName) > 1 ? $"{name}_{playName}_row{row}" : $"{name}_{playName}";

                    if (animPrefix != string.Empty)
                        name = $"{animPrefix}_{name}";

                    try
                    {
                        animation.LoadAnimation();

                        bool additive = animation.LayerType == LayerType.Additive;
                        List<WeaponLayerClip>? layers = layerContext != null && !additive ? layerContext.ForRow(row ?? -1) : null;
                        HandIkSetup? clipHands = additive ? null : hands;

                        FbxAnimationData Evaluate(string clipName, LayerInputs? inputs, int? frameCount = null) => weaponSkeleton != null
                            ? animation.EvaluateWeaponForFbx(entity.RuntimeRig, entity.Skeleton, weaponSkeleton, clipName, animation.LayerType, layers: layers, hands: clipHands, inputs: inputs, frameCount: frameCount, relativeToNeutral: additive && _config.GetExportAdditiveAsDelta())
                            : animation.EvaluateForFbx(entity.RuntimeRig, entity.Skeleton, clipName, animation.LayerType, layers: layers, hands: clipHands, inputs: inputs, frameCount: frameCount, relativeToNeutral: additive && _config.GetExportAdditiveAsDelta());

                        if (additive && idleBase is { } idle)
                        {
                            var idleLayers = layerContext!.ForRow(idle.Row);
                            var onTop = new WeaponLayerClip("additive", -1, 0, animation, TrackFrameMode.Clock, new LayerFrameSource(LayerFrameKind.Zero), PlaysOnOutput: true);

                            var played = idleLayers.Append(onTop).ToList();
                            var idlePose = idle.Clip.Evaluate(entity.RuntimeRig, entity.Skeleton, false, idleLayers, hands, null, 1, holdBase: true);
                            int length = Math.Max(animation.FrameCount, 1);

                            evaluated.Add((animation.Hash, weaponSkeleton != null
                                ? idle.Clip.EvaluateWeaponForFbx(entity.RuntimeRig, entity.Skeleton, weaponSkeleton, name, animation.LayerType, layers: played, hands: hands, frameCount: length, holdBase: true, neutralPose: idlePose)
                                : idle.Clip.EvaluateForFbx(entity.RuntimeRig, entity.Skeleton, name, animation.LayerType, layers: played, hands: hands, frameCount: length, holdBase: true, neutralPose: idlePose)));
                        }
                        else
                        {
                            evaluated.Add((animation.Hash, Evaluate(name, null)));
                        }

                        var driven = layers?.Where(x => x.WeightVariable is not null).Select(x => LayerInputs.NameOf(x.WeightVariable!.Value)).Where(x => x != null).Distinct().ToList();
                        foreach (string variant in driven ?? new())
                        {
                            int? cycle = null;
                            if (animation.FrameCount <= 1)
                            {
                                int longest = layers!.Where(x => x.WeightVariable is uint v && LayerInputs.NameOf(v) == variant)
                                    .Max(x => { x.Clip.LoadAnimation(); return x.Clip.FrameCount; });

                                if (longest > 1)
                                    cycle = longest;
                            }

                            evaluated.Add((animation.Hash, Evaluate($"{name}_{variant}", LayerInputs.Only(variant), cycle)));
                        }
                    }
                    catch (Exception e)
                    {
#if DEBUG
                        throw e;
#endif
                        Log.Error($"Skipping animation {animation.Hash}: {e.Message}");
                    }
                }
            }
        }

        if (unplayable > 0)
            Log.Info($"Skipped {unplayable} animations with no control groups matching rig {entity.RuntimeRig.Hash}");

        // all evaluated first so channels that stay at rest in every animation can be left out
        bool[,]? skipChannels = overrideSkele.All(_restValues.ContainsKey)
            ? FbxAnimationWriter.FindRestChannels(evaluated.Select(x => x.Data).ToList(), overrideSkele.Select(x => _restValues[x]).ToList())
            : null;

        if (_animationFolder != null && _skeletonSources.TryGetValue(overrideSkele, out List<BoneNode>? sourceBones))
        {
            WriteIndividualAnimations(_animationFolder, sourceBones, evaluated, skipChannels);
            return;
        }

        foreach ((FileHash hash, FbxAnimationData data) in evaluated)
        {
            try
            {
                FbxAnimationWriter.Write(_manager, fbxScene, overrideSkele, data, skipChannels);
            }
            catch (Exception e)
            {
#if DEBUG
                throw e;
#endif
                Log.Error($"Skipping animation {hash}: {e.Message}");
            }
        }
    }

    internal static List<S808081A9>? GetWeaponPoints(ExporterScene scene)
    {
        List<Entity> parts = new();
        foreach (ExporterEntity exported in scene.Entities)
        {
            try
            {
                Entity? weapon = exported.Entity ?? (exported.EntityHash != null ? FileResourcer.Get().GetFile<Entity>(exported.EntityHash) : null);
                if (weapon != null)
                    parts.Add(weapon);
            }
            catch (Exception e)
            {
                Log.Warning($"Couldnt read the weapon points of {exported.EntityHash}: {e.Message}");
            }
        }

        var merged = Entity.MergeWeaponPoints(parts);
        return merged.Count > 0 ? merged : null;
    }

    private readonly Dictionary<FbxNode, float[]> _restValues = new(ReferenceEqualityComparer.Instance);

    #region Individual animation files

    private string? _animationFolder;
    private string? _entityFbxPath;
    private readonly Dictionary<List<FbxNode>, List<BoneNode>> _skeletonSources = new(ReferenceEqualityComparer.Instance);

    private static string AnimationFolderFor(string fbxPath) => Path.Join(Path.GetDirectoryName(fbxPath) ?? string.Empty, "Animations", Path.GetFileName(fbxPath));

    private void AddAnimationsFor(string? fbxPath, Action add)
    {
        _animationFolder = _config.GetExportIndividualAnimations() && fbxPath != null ? AnimationFolderFor(fbxPath) : null;
        try
        {
            add();
        }
        finally
        {
            _animationFolder = null;
        }
    }

    private void WriteIndividualAnimations(string folder, List<BoneNode> bones, List<(FileHash Hash, FbxAnimationData Data)> evaluated, bool[,]? skipChannels)
    {
        var timer = Stopwatch.StartNew();
        Directory.CreateDirectory(folder);

        HashSet<string> used = new(StringComparer.OrdinalIgnoreCase);
        int written = 0;
        foreach ((FileHash hash, FbxAnimationData data) in evaluated)
        {
            try
            {
                string fileName = data.Name;
                foreach (char invalid in Path.GetInvalidFileNameChars())
                    fileName = fileName.Replace(invalid, '_');

                if (string.IsNullOrEmpty(fileName))
                    fileName = hash.ToString();

                string unique = fileName;
                for (int i = 2; !used.Add(unique); i++)
                    unique = $"{fileName}_{i}";

                FbxScene animScene = FbxScene.Create(_manager, unique);
                List<FbxNode> nodes = AddSkeleton(animScene, bones);
                FbxAnimationWriter.Write(_manager, animScene, nodes, data, skipChannels);
                SaveScene(animScene, Path.Join(folder, unique));

                foreach (FbxNode node in nodes)
                    _restValues.Remove(node);

                _skeletonSources.Remove(nodes);
                animScene.Clear();
                animScene.Destroy();
                written++;
            }
            catch (Exception e)
            {
#if DEBUG
                throw e;
#endif
                Log.Error($"Skipping animation {hash}: {e.Message}");
            }
        }

        Log.Debug($"Wrote {written} animation files to {folder} in {timer.ElapsedMilliseconds}ms");
    }

    #endregion

    private List<FbxNode> AddSkeleton(FbxScene fbxScene, List<BoneNode> boneNodes, string armatureName = "Armature")
    {
        FbxNode rootNode = null;
        List<FbxNode> skeletonNodes = new();
        List<BoneNode> nodes = new();
        foreach (BoneNode boneNode in boneNodes)
        {
            BoneNode newNode = boneNode;
            FbxSkeleton skeleton = FbxSkeleton.Create(_manager, boneNode.HashString);
            newNode.Node = FbxNode.Create(_manager, boneNode.HashString);
            skeleton.SetSkeletonType(FbxSkeleton.EType.eLimbNode);
            newNode.Node.SetNodeAttribute(skeleton);

            GetBindTransform(boneNode, out System.Numerics.Vector3 location, out GlmQuat rotation);
            if (boneNode.ParentNodeIndex != -1)
            {
                GetBindTransform(boneNodes[boneNode.ParentNodeIndex], out System.Numerics.Vector3 parentLocation, out GlmQuat parentRotation);
                GlmQuat inverseParent = parentRotation.Inverse();
                location = inverseParent.Rotate(location - parentLocation);
                rotation = inverseParent * rotation;
            }
            System.Numerics.Vector3 euler = EulerXyz.FromQuaternion(rotation, null);
            newNode.Node.LclTranslation.Set(new FbxDouble3(location.X, location.Y, location.Z));
            newNode.Node.LclRotation.Set(new FbxDouble3(euler.X, euler.Y, euler.Z));
            _restValues[newNode.Node] = new[] { location.X, location.Y, location.Z, euler.X, euler.Y, euler.Z, 1f, 1f, 1f };
            nodes.Add(newNode);
        }

        foreach (BoneNode node in nodes)
        {
            if (node.ParentNodeIndex != -1)
                nodes[node.ParentNodeIndex].Node.AddChild(node.Node);
            else
            {
                FbxSkeleton nodeatt = FbxSkeleton.Create(_manager, node.HashString);
                nodeatt.SetSkeletonType(FbxSkeleton.EType.eRoot);
                rootNode = FbxNode.Create(_manager, armatureName);
                rootNode.AddChild(node.Node);
                rootNode.SetNodeAttribute(nodeatt);
            }
            if (rootNode != null)
                fbxScene.GetRootNode().AddChild(rootNode);
            else
                skeletonNodes[node.ParentNodeIndex].AddChild(node.Node);
            skeletonNodes.Add(node.Node);
        }
        _skeletonSources[skeletonNodes] = boneNodes;
        return skeletonNodes;
    }

    private void GetBindTransform(BoneNode boneNode, out System.Numerics.Vector3 location, out GlmQuat rotation)
    {
        ObjectSpaceTransform bind = boneNode.DefaultObjectSpaceTransform;
        location = new System.Numerics.Vector3(bind.Translation.X, bind.Translation.Y, bind.Translation.Z);
        rotation = new GlmQuat(bind.QuaternionRotation.W, bind.QuaternionRotation.X, bind.QuaternionRotation.Y, bind.QuaternionRotation.Z).Normalized();
    }

    private static void MoveToRigBind(FbxMesh mesh, DynamicMeshPart part, Mat4[] toRigBind)
    {
        int count = part.VertexPositions.Count;
        bool weighted = part.VertexWeights.Count == count;
        var normals = mesh.GetLayer(0)?.GetNormals()?.GetDirectArray();
        var tangents = mesh.GetLayer(0)?.GetTangents()?.GetDirectArray();
        bool latest = Strategy.CurrentStrategy > TigerStrategy.DESTINY2_SHADOWKEEP_2999;

        for (int i = 0; i < count; i++)
        {
            Mat4? matrix = weighted ? BlendedBind(part.VertexWeights[i], toRigBind) : RigidBind(part.VertexPositions[i], toRigBind);
            if (matrix is not Mat4 m)
                continue;

            Vector4 p = part.VertexPositions[i];
            System.Numerics.Vector3 position = TransformPoint(m, new System.Numerics.Vector3(p.X, p.Y, p.Z));
            mesh.SetControlPointAt(new FbxVector4(position.X, position.Y, position.Z, 1), i);

            if (normals != null && i < part.VertexNormals.Count && i < normals.GetCount())
            {
                Vector4 n = part.VertexNormals[i];
                System.Numerics.Vector3 normal = TransformDirection(m, new System.Numerics.Vector3(n.X, n.Y, n.Z));
                normals.SetAt(i, new FbxVector4(normal.X, normal.Y, normal.Z));
            }

            if (tangents != null && i < part.VertexTangents.Count && i < tangents.GetCount())
            {
                Vector4 t = part.VertexTangents[i];
                Vector3 source = latest ? Vector4.QuaternionToEulerAngles(t) : new Vector3(t.X, t.Y, t.Z);
                System.Numerics.Vector3 tangent = TransformDirection(m, new System.Numerics.Vector3(source.X, source.Y, source.Z));
                tangents.SetAt(i, new FbxVector4(tangent.X, tangent.Y, tangent.Z));
            }
        }
    }

    private static Mat4? BlendedBind(VertexWeight vw, Mat4[] toRigBind)
    {
        float sum = 0;
        Mat4 result = default;
        for (int j = 0; j < 4; j++)
        {
            float w = vw.WeightValues[j];
            int bone = vw.WeightIndices[j];
            if (w <= 0 || bone < 0 || bone >= toRigBind.Length)
                continue;

            Mat4 m = toRigBind[bone];
            result.C0 += m.C0 * w; result.C1 += m.C1 * w; result.C2 += m.C2 * w; result.C3 += m.C3 * w;
            sum += w;
        }

        if (sum <= 0)
            return null;

        result.C0 /= sum; result.C1 /= sum; result.C2 /= sum; result.C3 /= sum;
        return result;
    }

    private static Mat4? RigidBind(Vector4 position, Mat4[] toRigBind)
    {
        int bone = (int)(position.W * 32767f + 0.1f);
        return bone >= 0 && bone < toRigBind.Length ? toRigBind[bone] : null;
    }

    private static System.Numerics.Vector3 TransformPoint(Mat4 m, System.Numerics.Vector3 p)
    {
        System.Numerics.Vector4 r = m.C0 * p.X + m.C1 * p.Y + m.C2 * p.Z + m.C3;
        return new System.Numerics.Vector3(r.X, r.Y, r.Z);
    }

    private static System.Numerics.Vector3 TransformDirection(Mat4 m, System.Numerics.Vector3 d)
    {
        System.Numerics.Vector4 r = m.C0 * d.X + m.C1 * d.Y + m.C2 * d.Z;
        var v = new System.Numerics.Vector3(r.X, r.Y, r.Z);
        return v.LengthSquared() > 0 ? System.Numerics.Vector3.Normalize(v) : v;
    }

    private void AddRigidWeightsToMesh(FbxMesh mesh, DynamicMeshPart meshPart, List<FbxNode> skeletonNodes, int boneCount, int boneOffset)
    {
        int[] bones = new int[meshPart.VertexPositions.Count];
        for (int i = 0; i < bones.Length; i++)
        {
            int bone = (int)(meshPart.VertexPositions[i].W * 32767f + 0.1f);
            if (bone < 0 || bone >= boneCount || bone + boneOffset >= skeletonNodes.Count)
                return;
            bones[i] = bone + boneOffset;
        }

        FbxSkin skin = FbxSkin.Create(_manager, "skinName");
        List<FbxCluster> weightClusters = new();
        foreach (FbxNode node in skeletonNodes)
        {
            FbxCluster weightCluster = FbxCluster.Create(_manager, node.GetName());
            weightCluster.SetLink(node);
            weightCluster.SetLinkMode(FbxCluster.ELinkMode.eTotalOne);
            weightCluster.SetTransformLinkMatrix(node.EvaluateGlobalTransform());
            weightClusters.Add(weightCluster);
        }

        for (int i = 0; i < bones.Length; i++)
            weightClusters[bones[i]].AddControlPointIndex(i, 1);

        foreach (FbxCluster c in weightClusters)
            skin.AddCluster(c);

        mesh.AddDeformer(skin);
    }

    private void AddWeightsToMesh(FbxMesh mesh, DynamicMeshPart meshPart, List<FbxNode> skeletonNodes, int boneOffset = 0)
    {
        FbxSkin skin = FbxSkin.Create(_manager, "skinName");
        HashSet<int> seen = new();

        List<FbxCluster> weightClusters = new();
        foreach (FbxNode node in skeletonNodes)
        {
            FbxCluster weightCluster = FbxCluster.Create(_manager, node.GetName());
            weightCluster.SetLink(node);
            weightCluster.SetLinkMode(FbxCluster.ELinkMode.eTotalOne);
            FbxAMatrix transform = node.EvaluateGlobalTransform();
            weightCluster.SetTransformLinkMatrix(transform);
            weightClusters.Add(weightCluster);
        }

        // Conversion lookup table
        Dictionary<uint, int> lookup = new();
        for (int i = 0; i < meshPart.VertexIndices.Count; i++)
        {
            lookup[meshPart.VertexIndices[i]] = i;
        }
        foreach (uint v in meshPart.VertexIndices)
        {
            VertexWeight vw = meshPart.VertexWeights[lookup[v]];
            for (int j = 0; j < 4; j++)
            {
                if (vw.WeightValues[j] != 0)
                {
                    int bone = vw.WeightIndices[j] + boneOffset;
                    if (bone < weightClusters.Count)
                    {
                        seen.Add(bone);
                        weightClusters[bone].AddControlPointIndex(lookup[v], (float)vw.WeightValues[j] / 255);
                    }
                }
            }
        }

        foreach (FbxCluster c in weightClusters)
        {
            skin.AddCluster(c);
        }

        mesh.AddDeformer(skin);
    }

    private void AddInstancedMesh(FbxScene fbxScene, List<ExporterPart> parts, List<Transform> transforms)
    {
        for (int i = 0; i < parts.Count; i++)
        {
            FbxMesh fbxMesh = AddVerticesAndIndices(parts[i]);
            for (int j = 0; j < transforms.Count; j++)
            {
                Transform transform = transforms[j];
                FbxNode node = FbxNode.Create(_manager, $"{parts[i].Name}_{i}_{j}");

                node.SetNodeAttribute(fbxMesh);

                node.LclTranslation.Set(new FbxDouble3(transform.Position.X, transform.Position.Y, transform.Position.Z));
                node.LclRotation.Set(new FbxDouble3(transform.Rotation.X, transform.Rotation.Y, transform.Rotation.Z));
                node.LclScaling.Set(new FbxDouble3(transform.Scale.X, transform.Scale.X, transform.Scale.X));

                fbxScene.GetRootNode().AddChild(node);
            }
        }
    }

    private FbxMesh AddPart(FbxScene fbxScene, ExporterPart part, bool isEntity = false)
    {
        FbxMesh fbxMesh = AddVerticesAndIndices(part);
        FbxNode node = FbxNode.Create(_manager, fbxMesh.GetName());
        node.SetNodeAttribute(fbxMesh);
        fbxScene.GetRootNode().AddChild(node);

        fbxMesh.AddTexcoords0(part);
        fbxMesh.AddNormals(part, isEntity);
        fbxMesh.AddTangents(part);
        fbxMesh.AddColours(part);
        fbxMesh.AddVertexAO(part);
        fbxMesh.AddExtraData(part);

        if (part.Material != null)
        {
            fbxMesh.AddMaterial(fbxScene, part.Material.Hash, node, part.Index);
        }

        fbxMesh.AddSmoothing();

        return fbxMesh;
    }

    private FbxMesh AddVerticesAndIndices(ExporterPart part)
    {
        FbxMesh mesh = FbxMesh.Create(_manager, part.Name);

        // Conversion lookup table
        Dictionary<uint, int> lookup = new();
        for (int i = 0; i < part.MeshPart.VertexIndices.Count; i++)
        {
            lookup[part.MeshPart.VertexIndices[i]] = i;
        }
        foreach (uint vertexIndex in part.MeshPart.VertexIndices)
        {
            // todo utilise dictionary to make this control point thing better maybe?
            Vector4 pos = part.MeshPart.VertexPositions[lookup[vertexIndex]];
            mesh.SetControlPointAt(new FbxVector4(pos.X, pos.Y, pos.Z, 1), lookup[vertexIndex]);
        }
        foreach (UIntVector3 face in part.MeshPart.Indices)
        {
            mesh.BeginPolygon();
            mesh.AddPolygon(lookup[face.X]);
            mesh.AddPolygon(lookup[face.Y]);
            mesh.AddPolygon(lookup[face.Z]);
            mesh.EndPolygon();
        }

        mesh.CreateLayer();
        return mesh;
    }
}

public static class FbxMeshExtensions
{
    public static void AddTexcoords0(this FbxMesh fbxMesh, ExporterPart part)
    {
        if (!part.MeshPart.VertexTexcoords0.Any())
        {
            return;
        }

        FbxLayerElementUV uvLayer = FbxLayerElementUV.Create(fbxMesh, "uv0");
        uvLayer.SetMappingMode(FbxLayerElement.EMappingMode.eByControlPoint);
        uvLayer.SetReferenceMode(FbxLayerElement.EReferenceMode.eDirect);
        foreach (Vector2 tx in part.MeshPart.VertexTexcoords0)
        {
            uvLayer.GetDirectArray().Add(new FbxVector2(tx.X, tx.Y));
        }
        fbxMesh.GetLayer(0).SetUVs(uvLayer);
    }

    public static void AddTexcoords1(this FbxMesh fbxMesh, ExporterPart part)
    {
        if (!part.MeshPart.VertexTexcoords1.Any())
        {
            return;
        }

        FbxLayerElementUV uvLayer = FbxLayerElementUV.Create(fbxMesh, "uv1");
        uvLayer.SetMappingMode(FbxLayerElement.EMappingMode.eByControlPoint);
        uvLayer.SetReferenceMode(FbxLayerElement.EReferenceMode.eDirect);
        foreach (Vector2 tx in part.MeshPart.VertexTexcoords1)
        {
            uvLayer.GetDirectArray().Add(new FbxVector2(tx.X, tx.Y));
        }

        if (fbxMesh.GetLayer(1) == null)
        {
            fbxMesh.CreateLayer();
        }

        fbxMesh.GetLayer(1).SetUVs(uvLayer);
    }

    public static void AddNormals(this FbxMesh fbxMesh, ExporterPart part, bool isEntity = false)
    {
        if (!part.MeshPart.VertexNormals.Any())
        {
            return;
        }

        FbxLayerElementNormal normalsLayer = FbxLayerElementNormal.Create(fbxMesh, "normalLayerName");
        normalsLayer.SetMappingMode(FbxLayerElement.EMappingMode.eByControlPoint);
        normalsLayer.SetReferenceMode(FbxLayerElement.EReferenceMode.eDirect);
        foreach (Vector4 normal in part.MeshPart.VertexNormals)
        {
            FbxVector4 vec4;

            if (Strategy.CurrentStrategy > TigerStrategy.DESTINY2_SHADOWKEEP_2999)
            {
                Vector3 euler = part.MeshPart is DynamicMeshPart ? new Vector3(normal.X, normal.Y, normal.Z) : Vector4.ConsiderQuatToEulerConvert(normal);
                vec4 = new FbxVector4(euler.X, euler.Y, euler.Z);
            }
            else
            {
                vec4 = new FbxVector4(normal.X, normal.Y, normal.Z);
            }
            normalsLayer.GetDirectArray().Add(vec4);
        }
        fbxMesh.GetLayer(0).SetNormals(normalsLayer);
    }

    public static void AddTangents(this FbxMesh fbxMesh, ExporterPart part)
    {
        if (!part.MeshPart.VertexTangents.Any())
        {
            return;
        }

        FbxLayerElementTangent tangentsLayer = FbxLayerElementTangent.Create(fbxMesh, "tangentLayerName");
        tangentsLayer.SetMappingMode(FbxLayerElement.EMappingMode.eByControlPoint);
        tangentsLayer.SetReferenceMode(FbxLayerElement.EReferenceMode.eDirect);
        // todo more efficient to do AddMultiple
        foreach (Vector4 tangent in part.MeshPart.VertexTangents)
        {
            FbxVector4 vec4;

            if (Strategy.CurrentStrategy > TigerStrategy.DESTINY2_SHADOWKEEP_2999)
            {
                Vector3 euler = Vector4.QuaternionToEulerAngles(tangent);
                vec4 = new FbxVector4(euler.X, euler.Y, euler.Z);
            }
            else
            {
                vec4 = new FbxVector4(tangent.X, tangent.Y, tangent.Z);
            }
            tangentsLayer.GetDirectArray().Add(vec4);
        }
        fbxMesh.GetLayer(0).SetTangents(tangentsLayer);
    }

    public static void AddColours(this FbxMesh fbxMesh, ExporterPart part)
    {
        if (!part.MeshPart.VertexColours.Any())
        {
            return;
        }

        FbxLayerElementVertexColor colLayer = FbxLayerElementVertexColor.Create(fbxMesh, "colourLayerName");
        colLayer.SetMappingMode(FbxLayerElement.EMappingMode.eByControlPoint);
        colLayer.SetReferenceMode(FbxLayerElement.EReferenceMode.eDirect);
        foreach (Vector4 colour in part.MeshPart.VertexColours)
        {
            colLayer.GetDirectArray().Add(new FbxColor(colour.X, colour.Y, colour.Z, colour.W));
        }
        fbxMesh.GetLayer(0).SetVertexColors(colLayer);
    }

    public static void AddExtraData(this FbxMesh fbxMesh, ExporterPart part)
    {
        if (!part.MeshPart.VertexExtraData.Any())
        {
            return;
        }

        foreach (KeyValuePair<int, List<Vector4>> entry in part.MeshPart.VertexExtraData)
        {
            FbxLayerElementVertexColor dataLayer = FbxLayerElementVertexColor.Create(fbxMesh, $"data{entry.Key}");
            dataLayer.SetMappingMode(FbxLayerElement.EMappingMode.eByControlPoint);
            dataLayer.SetReferenceMode(FbxLayerElement.EReferenceMode.eDirect);
            foreach (Vector4 data in entry.Value)
            {
                dataLayer.GetDirectArray().Add(new FbxColor(data.X, data.Y, data.Z, data.W));
            }

            if (fbxMesh.GetLayer(entry.Key + 1) == null)
            {
                fbxMesh.CreateLayer();
                fbxMesh.GetLayer(entry.Key + 1).SetVertexColors(dataLayer);
            }
        }
    }

    public static void AddSlotColours(this FbxMesh fbxMesh, DynamicMeshPart meshPart)
    {
        if (!meshPart.VertexColourSlots.Any())
            return;

        FbxLayerElementVertexColor colLayer = FbxLayerElementVertexColor.Create(fbxMesh, "slots");
        colLayer.SetMappingMode(FbxLayerElement.EMappingMode.eByControlPoint);
        colLayer.SetReferenceMode(FbxLayerElement.EReferenceMode.eDirect);
        if (meshPart.PrimitiveType == PrimitiveType.Triangles && meshPart.GearDyeChangeColorIndex != 0xFF)
        {
            // uuuuh
            if (meshPart.IsPhysics)
                meshPart.VertexColourSlots.Clear();

            DynamicMeshPart.AddVertexColourSlotInfo(meshPart, meshPart.GearDyeChangeColorIndex);
            for (int i = 0; i < meshPart.VertexPositions.Count; i++)
            {
                colLayer.GetDirectArray().Add(new FbxColor(meshPart.VertexColourSlots[0].X, meshPart.VertexColourSlots[0].Y, meshPart.VertexColourSlots[0].Z, meshPart.VertexColourSlots[0].W));
            }
        }
        else
        {
            foreach (Vector4 colour in meshPart.VertexColourSlots)
            {
                colLayer.GetDirectArray().Add(new FbxColor(colour.X, colour.Y, colour.Z, colour.W));
            }
        }

        if (fbxMesh.GetLayer(1) == null)
        {
            fbxMesh.CreateLayer();
        }

        fbxMesh.GetLayer(1).SetVertexColors(colLayer);
    }

    public static void AddVertexAO(this FbxMesh fbxMesh, ExporterPart part)
    {
        if (!part.MeshPart.VertexAO.Any())
            return;

        FbxLayerElementVertexColor colLayer = FbxLayerElementVertexColor.Create(fbxMesh, "VertexAO");
        colLayer.SetMappingMode(FbxLayerElement.EMappingMode.eByControlPoint);
        colLayer.SetReferenceMode(FbxLayerElement.EReferenceMode.eDirect);
        foreach (Vector4 colour in part.MeshPart.VertexAO)
        {
            colLayer.GetDirectArray().Add(new FbxColor(colour.X, colour.Y, colour.Z, colour.W));
        }

        if (fbxMesh.GetLayer(1) == null)
            fbxMesh.CreateLayer();

        fbxMesh.GetLayer(1).SetVertexColors(colLayer);
    }

    public static void AddMaterial(this FbxMesh fbxMesh, FbxScene scene, FileHash materialHash, FbxNode fbxNode, int index)
    {
        // todo why scene here?
        FbxSurfacePhong fbxMaterial = FbxSurfacePhong.Create(scene, materialHash.ToString());
        FbxLayerElementMaterial materialLayer =
            FbxLayerElementMaterial.Create(fbxMesh, $"matlayer_{fbxNode.GetName()}_{index}");
        fbxMaterial.DiffuseFactor.Set(1);
        fbxNode.SetShadingMode(FbxNode.EShadingMode.eTextureShading);
        fbxNode.AddMaterial(fbxMaterial);

        // if this doesnt exist, it wont load the material slots in unreal
        materialLayer.SetMappingMode(FbxLayerElement.EMappingMode.eAllSame);
        fbxMesh.GetLayer(0).SetMaterials(materialLayer);
    }

    public static void AddSmoothing(this FbxMesh fbxMesh)
    {
        FbxLayerElementSmoothing smoothingLayer = FbxLayerElementSmoothing.Create(fbxMesh, $"smoothingLayer");
        smoothingLayer.SetMappingMode(FbxLayerElement.EMappingMode.eByEdge);
        smoothingLayer.SetReferenceMode(FbxLayerElement.EReferenceMode.eDirect);

        FbxArrayInt edges = fbxMesh.mEdgeArray;
        int numEdges = edges.GetCount();
        for (int i = 0; i < numEdges; i++)
        {
            smoothingLayer.GetDirectArray().Add(i);
        }

        fbxMesh.GetLayer(0).SetSmoothing(smoothingLayer);
        fbxMesh.SetMeshSmoothness(FbxMesh.ESmoothness.eFine);
    }
}
