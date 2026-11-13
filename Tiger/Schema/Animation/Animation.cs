using Arithmic;
using Tiger.Schema.Entity;

namespace Tiger.Schema.Animation;

public class Animation : Tag<SAnimationClip>
{
    public Animation(FileHash hash, bool shouldParse = true) : base(hash, shouldParse)
    {
    }

    private readonly object _loadLock = new();
    private volatile bool _loaded;

    public void LoadAnimation()
    {
        if (_loaded)
            return;

        lock (_loadLock) // just to be safe
        {
            if (_loaded)
                return;

            LoadAnimationCore();
            _loaded = true;
        }
    }

    private void LoadAnimationCore()
    {
        AnimationHash = _tag.AnimationHash;
        FrameCount = _tag.FrameCount;
        NodeCount = _tag.GetNodeCount();
        RigControlCount = _tag.GetRigControlCount();
        RigComponents = _tag.RigComponents;

        RetargetKeys = _tag.Unk150.Select(x => x.StringHash.Hash32).ToArray();
        LayerType = _tag.LayerType;

        IsLayer = _tag.LayerType == LayerType.Additive;
        IsReplacementLayer = _tag.LayerType == LayerType.Replacement;
        IsPoseLayer = _tag.PoseSpace != 0; // unsure

        using TigerReader reader = GetReader();

        if (Strategy.IsD1())
        {
            var controlMaps = _tag.ControlMapsD1.Value;
            Maps = new ControlMaps
            {
                StaticScale = PrimitiveArrays.ReadByte(reader, controlMaps.StaticScaleControlMap).Select(value => (ushort)value).ToArray(),
                StaticRotation = PrimitiveArrays.ReadByte(reader, controlMaps.StaticRotationControlMap).Select(value => (ushort)value).ToArray(),
                StaticTranslation = PrimitiveArrays.ReadByte(reader, controlMaps.StaticTranslationControlMap).Select(value => (ushort)value).ToArray(),
                AnimatedScale = PrimitiveArrays.ReadByte(reader, controlMaps.AnimatedScaleControlMap).Select(value => (ushort)value).ToArray(),
                AnimatedRotation = PrimitiveArrays.ReadByte(reader, controlMaps.AnimatedRotationControlMap).Select(value => (ushort)value).ToArray(),
                AnimatedTranslation = PrimitiveArrays.ReadByte(reader, controlMaps.AnimatedTranslationControlMap).Select(value => (ushort)value).ToArray(),
            };
        }
        else
        {
            var controlMaps = _tag.ControlMapsD2.Value;
            Maps = new ControlMaps
            {
                StaticScale = PrimitiveArrays.ReadUInt16(reader, controlMaps.StaticScaleControlMap),
                StaticRotation = PrimitiveArrays.ReadUInt16(reader, controlMaps.StaticRotationControlMap),
                StaticTranslation = PrimitiveArrays.ReadUInt16(reader, controlMaps.StaticTranslationControlMap),
                AnimatedScale = PrimitiveArrays.ReadUInt16(reader, controlMaps.AnimatedScaleControlMap),
                AnimatedRotation = PrimitiveArrays.ReadUInt16(reader, controlMaps.AnimatedRotationControlMap),
                AnimatedTranslation = PrimitiveArrays.ReadUInt16(reader, controlMaps.AnimatedTranslationControlMap),
            };
        }


        Static = ReadStatic(reader);
        Animated = ReadAnimated(reader);
    }

    public TigerHash AnimationHash;
    public uint[] RetargetKeys = Array.Empty<uint>();

    public LayerType LayerType;
    public bool IsLayer;
    public bool IsReplacementLayer;
    public bool IsPoseLayer;

    public int FrameCount;
    public int NodeCount;
    public int RigControlCount;
    public CodecData? Static;
    public CodecData? Animated;
    public ControlMaps Maps = new();
    public List<S80808C5F> RigComponents;

    private CodecData? ReadStatic(TigerReader reader)
    {
        if (_tag.StaticBoneData.GetValue(reader) is S80808B40 staticBoneData)
            return FromPoseQuantized(staticBoneData, reader);
        else if (_tag.StaticBoneData.ResourceClassHash != TigerHash.InvalidHash32)
        {
            var classId = Helpers.GetClassHashForStrategy(typeof(S80808B40), Strategy.CurrentStrategy);
            throw new Exception($"{Hash}: Should be 0x{classId:X8} but is {_tag.StaticBoneData.ResourceClassHash:X8}");
        }

        return null;
    }

    private CodecData? ReadAnimated(TigerReader reader)
    {
        if (_tag.AnimatedBoneData.GetValue(reader) is S80808B43 compressed)
            return FromCompressed(compressed, reader);
        else if (_tag.AnimatedBoneData.GetValue(reader) is S80808B42 uncompressed)
            return FromUncompressed(uncompressed, reader);
        else if (_tag.AnimatedBoneData.GetValue(reader) is S80808B40 poseQuantized)
            return FromPoseQuantized(poseQuantized, reader);
        else if (_tag.AnimatedBoneData.GetValue(reader) is S80808B44 raw)
            return FromRaw(raw, reader);
        else if (_tag.AnimatedBoneData.ResourceClassHash != TigerHash.InvalidHash32)
            throw new NotImplementedException($"Unknown {_tag.AnimatedBoneData.ResourceClassHash:X8}");

        return null;
    }
    private void CheckCodec(AnimationCodecType actual, AnimationCodecType expected)
    {
        if (actual != expected)
            throw new Exception($"{Hash}: Should be {expected} but is {actual}");
    }

    private CodecData FromPoseQuantized(S80808B40 data, TigerReader reader)
    {
        CheckCodec(data.CodecType, AnimationCodecType.PoseQuantized);
        return new CodecData
        {
            CodecType = data.CodecType,
            ScaleStreamCount = data.ScaleStreamCount,
            RotationStreamCount = data.RotationStreamCount,
            TranslationStreamCount = data.TranslationStreamCount,
            FrameCount = data.FrameCount,
            ScaleExtent = data.ScaleStreamQuantization.Extent,
            ScaleMinimum = data.ScaleStreamQuantization.Minimum,
            TranslationExtent = new[] { data.TranslationStreamQuantization.Extent.X, data.TranslationStreamQuantization.Extent.Y, data.TranslationStreamQuantization.Extent.Z },
            TranslationMinimum = new[] { data.TranslationStreamQuantization.Minimum.X, data.TranslationStreamQuantization.Minimum.Y, data.TranslationStreamQuantization.Minimum.Z },
            StreamData = PrimitiveArrays.ReadUInt16(reader, data.StreamData),
        };
    }

    private CodecData FromUncompressed(S80808B42 data, TigerReader reader)
    {
        CheckCodec(data.CodecType, AnimationCodecType.Uncompressed);
        return new CodecData
        {
            CodecType = data.CodecType,
            ScaleStreamCount = data.ScaleStreamCount,
            RotationStreamCount = data.RotationStreamCount,
            TranslationStreamCount = data.TranslationStreamCount,
            FrameCount = data.FrameCount,
            StreamData = PrimitiveArrays.ReadUInt16(reader, data.StreamData),
            QuantizationExtents = PrimitiveArrays.ReadSingle(reader, data.QuantizationExtents),
            QuantizationMinimums = PrimitiveArrays.ReadSingle(reader, data.QuantizationMinimums),
        };
    }

    private CodecData FromCompressed(S80808B43 data, TigerReader reader)
    {
        CheckCodec(data.CodecType, AnimationCodecType.Compressed);
        return new CodecData
        {
            CodecType = data.CodecType,
            ScaleStreamCount = data.ScaleStreamCount,
            RotationStreamCount = data.RotationStreamCount,
            TranslationStreamCount = data.TranslationStreamCount,
            UncompressedData = PrimitiveArrays.ReadInt16(reader, data.UncompressedData),
            CompressedData = PrimitiveArrays.ReadInt16(reader, data.CompressedData),
            KeyframeDeltas = PrimitiveArrays.ReadByte(reader, data.KeyframeDeltas),
            InterpolationData = PrimitiveArrays.ReadByte(reader, data.InterpolationData),
            QuantizationExtents = PrimitiveArrays.ReadSingle(reader, data.QuantizationExtents),
            QuantizationMinimums = PrimitiveArrays.ReadSingle(reader, data.QuantizationMinimums),
            UnkArray7 = GetUnkArray7(reader, data.Unk70),
        };
    }

    // apparently UnkArray7 can be a uint32 array as well? whack
    private static int[] GetUnkArray7(TigerReader reader, DynamicArrayUnloaded<SInt16> array)
    {
        if (array.Count <= 0)
            return Array.Empty<int>();

        long offset = array.Offset.AbsoluteOffset;
        reader.Seek(offset - 8, SeekOrigin.Begin);
        if (reader.ReadUInt32() != 0x80800007)
            return PrimitiveArrays.ReadInt16(reader, array).Select(x => (int)x).ToArray();

        var result = new int[array.Count];
        reader.Seek(offset, SeekOrigin.Begin);
        for (int i = 0; i < result.Length; i++)
            result[i] = reader.ReadInt32();

        return result;
    }

    private CodecData FromRaw(S80808B44 data, TigerReader reader)
    {
        CheckCodec(data.CodecType, AnimationCodecType.Raw);
        return new CodecData
        {
            CodecType = data.CodecType,
            ScaleStreamCount = data.ScaleStreamCount,
            RotationStreamCount = data.RotationStreamCount,
            TranslationStreamCount = data.TranslationStreamCount,
            FrameCount = data.FrameCount,
            RawScales = PrimitiveArrays.ReadSingle(reader, data.Scales),
            RawRotations = PrimitiveArrays.ReadVector4(reader, data.Rotations),
            RawTranslations = PrimitiveArrays.ReadVector4(reader, data.Translations),
        };
    }

    // decodes the clip and runs it on the rig
    public BoneAnimation[] Evaluate(
        EntityRuntimeRig rig, EntitySkeleton skeleton,
        bool localSpace = true, IReadOnlyList<WeaponLayerClip>? layers = null, HandIkSetup? hands = null, LayerInputs? inputs = null, int? frameCount = null,
        bool holdBase = false)
    {
        var controls = AnimationDecoder.Decode(this);
        var objectSpace = RigRetarget.Retarget(this, controls, skeleton, rig, layers, hands, inputs, frameCount, holdBase);
        return localSpace ? RigRetarget.ToLocalSpace(this, objectSpace, skeleton) : objectSpace;
    }

    public FbxAnimationData EvaluateForFbx(
        EntityRuntimeRig rig, EntitySkeleton skeleton, string name, LayerType layerType,
        double frameRate = 30, IReadOnlyList<WeaponLayerClip>? layers = null, HandIkSetup? hands = null, LayerInputs? inputs = null, int? frameCount = null,
        bool relativeToNeutral = false, bool holdBase = false, BoneAnimation[]? neutralPose = null)
    {
        var objectSpace = Evaluate(rig, skeleton, false, layers, hands, inputs, frameCount, holdBase);
        var neutral = neutralPose ?? (relativeToNeutral ? RigRetarget.NeutralPose(skeleton, rig) : null);
        return FbxAnimationBuilder.Build(name, objectSpace, skeleton, layerType, frameCount ?? FrameCount, frameRate, neutral);
    }

    public FbxAnimationData EvaluateWeaponForFbx(
        EntityRuntimeRig rig, EntitySkeleton rigSkeleton, EntitySkeleton weaponSkeleton, string name, LayerType layerType,
        double frameRate = 30, IReadOnlyList<WeaponLayerClip>? layers = null, HandIkSetup? hands = null, LayerInputs? inputs = null, int? frameCount = null,
        bool relativeToNeutral = false, bool holdBase = false, BoneAnimation[]? neutralPose = null)
    {
        int first = AnimationSkinning.WeaponFirstBone(rigSkeleton, weaponSkeleton);
        var objectSpace = Evaluate(rig, rigSkeleton, false, layers, hands, inputs, frameCount, holdBase);
        var weaponBones = weaponSkeleton.BoneNodes;

        var anchor = RigTransform.Compose(
            RigTransform.FromObjectSpace(weaponBones[0].DefaultObjectSpaceTransform),
            ToRigTransform(objectSpace[first], 0).Inverse());

        var weapon = AnchorWeapon(objectSpace, first, weaponBones.Count, anchor);

        var neutralRig = neutralPose ?? (relativeToNeutral ? RigRetarget.NeutralPose(rigSkeleton, rig) : null);
        var neutral = neutralRig != null ? AnchorWeapon(neutralRig, first, weaponBones.Count, anchor) : null;

        return FbxAnimationBuilder.Build(name, weapon, weaponSkeleton, layerType, frameCount ?? FrameCount, frameRate, neutral);
    }

    private static BoneAnimation[] AnchorWeapon(BoneAnimation[] objectSpace, int first, int count, RigTransform anchor)
    {
        var weapon = new BoneAnimation[count];
        for (int i = 0; i < weapon.Length; i++)
        {
            BoneAnimation source = objectSpace[first + i];
            int frames = source.Rotations.Length;
            var bone = new BoneAnimation
            {
                BoneHash = source.BoneHash,
                Scales = new System.Numerics.Vector3[frames],
                Rotations = new System.Numerics.Vector4[frames],
                Translations = new System.Numerics.Vector3[frames],
            };

            for (int f = 0; f < frames; f++)
            {
                RigTransform t = RigTransform.Compose(anchor, ToRigTransform(source, f));
                bone.Rotations[f] = new System.Numerics.Vector4(t.Rotation.X, t.Rotation.Y, t.Rotation.Z, t.Rotation.W);
                bone.Translations[f] = t.Translation;
                bone.Scales[f] = source.Scales[f] * anchor.Scale;
            }
            weapon[i] = bone;
        }

        return weapon;
    }

    private static RigTransform ToRigTransform(BoneAnimation bone, int frame)
    {
        var r = bone.Rotations[frame];
        return new RigTransform(
            System.Numerics.Quaternion.Normalize(new System.Numerics.Quaternion(r.X, r.Y, r.Z, r.W)),
            bone.Translations[frame],
            bone.Scales[frame].X);
    }

    public CameraTracks? TryReadCamera()
    {
        try
        {
            using TigerReader reader = GetReader();
            if (_tag.ExtraTracks is null || _tag.ExtraTracks.GetValue(reader) is not S80808B4C block || block.Unk10.Count == 0)
                return null;

            int frames = Math.Max(block.FrameCount, 1);
            var descriptors = block.Unk10.Select(x => x.Unk00).ToList();
            var animated = Enumerable.Range(0, descriptors.Count).Where(x => (descriptors[x] & 0x4000) != 0).ToList();

            float[][] channels = new float[descriptors.Count][];
            for (int c = 0; c < channels.Length; c++)
            {
                float minimum = c < block.Unk40.Count ? block.Unk40[c].Value : 0f;
                float extent = c < block.Unk30.Count ? block.Unk30[c].Value : 0f;

                int stream = animated.IndexOf(c);
                if (stream < 0 || block.Unk20.Count < frames * animated.Count)
                {
                    channels[c] = new[] { minimum };
                    continue;
                }

                channels[c] = new float[frames];
                for (int f = 0; f < frames; f++)
                    channels[c][f] = block.Unk20[stream * frames + f].Value / 65535f * extent + minimum;
            }

            return new CameraTracks { FrameCount = frames, Channels = channels };
        }
        catch (Exception e)
        {
            Log.Warning($"Couldnt read the camera tracks of {Hash}: {e.Message}");
            return null;
        }
    }

    public HandConstraintTracks? TryReadHandConstraints()
    {
        try
        {
            return ReadHandConstraints();
        }
        catch (Exception e)
        {
            Log.Warning($"Couldnt read the hand constraints of {Hash}: {e.Message}");
            return null;
        }
    }

    private HandConstraintTracks? ReadHandConstraints()
    {
        using TigerReader reader = GetReader();
        if (_tag.HandConstraints.GetValue(reader) is not S80808B2A constraints || constraints.Constraints.Count == 0)
            return null;

        DecodedStreams? offsets = null;
        int offsetFrames = 0;

        if (_tag.HandOffsets.GetValue(reader) is S80808B42 offsetData)
        {
            offsets = AnimationDecoder.DecodeStreams(FromUncompressed(offsetData, reader), _tag.FrameCount);
            offsetFrames = offsetData.FrameCount;
        }

        float[][]? weights = _tag.HandWeights.GetValue(reader) is S80808B4C weightData
            ? HandConstraintTracks.DecodeScalars(weightData, _tag.FrameCount) : null;

        var tracks = new HandConstraintTracks { FrameCount = _tag.FrameCount };
        for (int i = 0; i < constraints.Constraints.Count; i++)
        {
            S80808B2D constraint = constraints.Constraints[i];
            tracks.Constraints.Add(new HandConstraintTracks.Constraint
            {
                RootControl = constraint.ChainRootControl,
                EndControl = constraint.ChainEndControl,
                PointName = constraint.PointName.Hash32,
                Weight = weights != null && i < weights.Length ? weights[i] : Array.Empty<float>(),
                Offsets = offsets != null ? HandConstraintTracks.Offsets(offsets, i, offsetFrames) : Array.Empty<RigTransform>(),
            });
        }

        return tracks;
    }

    public RootMotion? ReadRootMotion()
    {
        using TigerReader reader = GetReader();
        if (_tag.RootMotionTrack.GetValue(reader) is not S80808B42 track)
        {
            if (_tag.RootMotionTrack.ResourceClassHash != TigerHash.InvalidHash32)
                throw new NotSupportedException($"{Hash}: root motion is {_tag.RootMotionTrack.ResourceClassHash:X8}, should be 80808B42");

            return null;
        }

        var data = FromUncompressed(track, reader);
        if (data.ScaleStreamCount != 0 || data.RotationStreamCount != 1 || data.TranslationStreamCount != 1)
            throw new NotSupportedException($"{Hash}: root motion should be one rotation and one translation track");

        if (data.FrameCount != _tag.FrameCount)
            throw new Exception($"{Hash}: root motion has {data.FrameCount} frames, the clip has {_tag.FrameCount}");

        var streams = AnimationDecoder.DecodeStreams(data, _tag.FrameCount);
        var c = _tag.CycleTransform;

        var cycle = new RigTransform(
            System.Numerics.Quaternion.Normalize(new System.Numerics.Quaternion(c.Rot.X, c.Rot.Y, c.Rot.Z, c.Rot.W)),
            new System.Numerics.Vector3(c.Trans.X, c.Trans.Y, c.Trans.Z),
            c.Scale);

        return new RootMotion(_tag.ExtractionMode, cycle, streams.Rotations[0], streams.Translations[0]);
    }


    public void Debug()
    {
        using TigerReader reader = GetReader();
        if (_tag.StaticBoneData.GetValue(reader) is S80808B40)
            _ = false;
        else if (_tag.StaticBoneData.ResourceClassHash != TigerHash.InvalidHash32)
        {
            var classId = Helpers.GetClassHashForStrategy(typeof(S80808B40), Strategy.CurrentStrategy);
            Log.Debug($"{Hash} StaticBoneData: Should be 0x{classId:X8} but is {_tag.StaticBoneData.ResourceClassHash:X8}");
        }

        if (_tag.AnimatedBoneData.GetValue(reader) is S80808B43 or S80808B42 or S80808B40)
            _ = false;
        else if (_tag.AnimatedBoneData.GetValue(reader) is S80808B44 raw)
            Log.Debug($"{Hash} AnimatedBoneData: Raw ({raw.CodecType})");
        else if (_tag.AnimatedBoneData.ResourceClassHash != TigerHash.InvalidHash32)
            Log.Debug($"{Hash} AnimatedBoneData: Unknown {_tag.AnimatedBoneData.ResourceClassHash:X8}");
    }
}

public class CodecData
{
    public AnimationCodecType CodecType;
    public int ScaleStreamCount;
    public int RotationStreamCount;
    public int TranslationStreamCount;
    public int FrameCount;
    public float[] QuantizationExtents = Array.Empty<float>();
    public float[] QuantizationMinimums = Array.Empty<float>();
    public short[] UncompressedData = Array.Empty<short>();
    public short[] CompressedData = Array.Empty<short>();
    public byte[] KeyframeDeltas = Array.Empty<byte>();
    public byte[] InterpolationData = Array.Empty<byte>();
    public int[] UnkArray7 = Array.Empty<int>();
    public ushort[] StreamData = Array.Empty<ushort>();
    public float ScaleExtent;
    public float ScaleMinimum;
    public float[] TranslationExtent = new float[3];
    public float[] TranslationMinimum = new float[3];
    public float[] RawScales = Array.Empty<float>();
    public System.Numerics.Vector4[] RawRotations = Array.Empty<System.Numerics.Vector4>();
    public System.Numerics.Vector4[] RawTranslations = Array.Empty<System.Numerics.Vector4>();
}

public class ControlMaps
{
    public ushort[] StaticScale = Array.Empty<ushort>();
    public ushort[] StaticRotation = Array.Empty<ushort>();
    public ushort[] StaticTranslation = Array.Empty<ushort>();
    public ushort[] AnimatedScale = Array.Empty<ushort>();
    public ushort[] AnimatedRotation = Array.Empty<ushort>();
    public ushort[] AnimatedTranslation = Array.Empty<ushort>();
}

public class CameraTracks
{
    public int FrameCount;
    public float[][] Channels = Array.Empty<float[]>();

    public float? FocalLength(int frame) => Sample(0, frame);
    public float? SharpNear(int frame) => Sample(4, frame);
    public float? SharpFar(int frame) => Sample(5, frame);
    public float? NearBlurAmount(int frame) => Sample(7, frame);
    public float? FarBlurAmount(int frame) => Sample(8, frame);

    private float? Sample(int channel, int frame)
    {
        if (channel >= Channels.Length || Channels[channel].Length == 0)
            return null;

        return Channels[channel][Math.Clamp(frame, 0, Channels[channel].Length - 1)];
    }
}
