using Internal.Fbx;
using Tiger.Schema.Animation;

namespace Tiger.Exporters;

/// <summary>
/// Writes an <see cref="FbxAnimationData"/> onto an FBX skeleton as an animation stack: one translation, rotation and
/// scale curve per bone. FBX is not thread-safe, so call this from the same thread as the rest of the export.
/// </summary>
internal static class FbxAnimationWriter
{
    /// <param name="skeletonNodes">The skeleton's nodes in bone order, as returned by AddSkeleton.</param>
    /// <param name="skipChannels">[bone, channel] channels that get no curve, see <see cref="FindRestChannels"/>.</param>
    public static void Write(FbxManager manager, FbxScene scene, IReadOnlyList<FbxNode> skeletonNodes, FbxAnimationData animation, bool[,]? skipChannels = null)
    {
        if (skeletonNodes.Count != animation.Bones.Length)
        {
            throw new ArgumentException($"The skeleton has {skeletonNodes.Count} nodes but the animation has curves for {animation.Bones.Length} bones");
        }

        if (animation.FrameCount <= 0)
        {
            return;
        }

        FbxAnimLayer layer = CreateLayer(scene, string.IsNullOrEmpty(animation.Name) ? "Animation" : animation.Name, animation.LayerType, animation.FrameCount, animation.FrameRate);
        WriteCurves(layer, skeletonNodes, animation, skipChannels);
    }

    internal static FbxAnimLayer CreateLayer(FbxScene scene, string name, LayerType layerType, int frameCount, double frameRate)
    {
        FbxAnimStack stack = FbxAnimStack.Create(scene, name);
        FbxAnimLayer layer = FbxAnimLayer.Create(scene, $"{layerType}");
        stack.AddMember(layer);
        scene.SetCurrentAnimationStack(stack);

        if (Math.Abs(frameRate - 30) < 1e-6)
        {
            scene.GetGlobalSettings().SetTimeMode(FbxTime.EMode.eFrames30);
        }
        else
        {
            scene.GetGlobalSettings().SetTimeMode(FbxTime.EMode.eCustom);
            scene.GetGlobalSettings().SetCustomFrameRate(frameRate);
        }

        stack.SetLocalTimeSpan(new FbxTimeSpan(SecondsToTime(0), SecondsToTime((frameCount - 1) / frameRate)));
        return layer;
    }

    internal static void WriteCurves(FbxAnimLayer layer, IReadOnlyList<FbxNode> skeletonNodes, FbxAnimationData animation, bool[,]? skipChannels = null, bool reduce = false)
    {
        if (skeletonNodes.Count != animation.Bones.Length)
        {
            throw new ArgumentException($"The skeleton has {skeletonNodes.Count} nodes but the animation has curves for {animation.Bones.Length} bones");
        }

        string[] components = { FbxWrapperNative.FBXSDK_CURVENODE_COMPONENT_X, FbxWrapperNative.FBXSDK_CURVENODE_COMPONENT_Y, FbxWrapperNative.FBXSDK_CURVENODE_COMPONENT_Z };
        for (int i = 0; i < skeletonNodes.Count; i++)
        {
            FbxNode node = skeletonNodes[i];
            float[][] channels = Channels(animation.Bones[i]);
            for (int channel = 0; channel < ChannelCount; channel++)
            {
                if (skipChannels != null && skipChannels[i, channel])
                    continue;

                FbxProperty property = channel < 3 ? node.LclTranslation : channel < 6 ? node.LclRotation : node.LclScaling;
                WriteChannel(property, layer, components[channel % 3], channels[channel], animation.FrameRate, reduce ? Tolerances[channel] : 0);
            }
        }
    }

    private const int ChannelCount = 9;
    private static readonly float[] Tolerances =
    {
        TranslationTolerance, TranslationTolerance, TranslationTolerance,
        RotationTolerance, RotationTolerance, RotationTolerance,
        ScaleTolerance, ScaleTolerance, ScaleTolerance
    };

    // translation xyz, rotation xyz, scale xyz
    private static float[][] Channels(FbxBoneCurves c) => new[]
    {
        c.TranslationX, c.TranslationY, c.TranslationZ,
        c.RotationX, c.RotationY, c.RotationZ,
        c.ScaleX, c.ScaleY, c.ScaleZ
    };

    /// <summary>
    /// [bone, channel] channels that stay at the bone's rest value in every animation. Those dont need a curve at all,
    /// most of the export time is spent creating and writing curves. It has to hold for every animation since in Blender
    /// a channel without a curve keeps whatever the previous action left it at.
    /// </summary>
    /// <param name="restValues">Per bone, the 9 rest pose local values the skeleton nodes were created with.</param>
    public static bool[,] FindRestChannels(IReadOnlyList<FbxAnimationData> animations, IReadOnlyList<float[]> restValues)
    {
        var skip = new bool[restValues.Count, ChannelCount];
        for (int bone = 0; bone < restValues.Count; bone++)
        {
            for (int channel = 0; channel < ChannelCount; channel++)
            {
                float rest = restValues[bone][channel];
                float tolerance = Tolerances[channel];
                skip[bone, channel] = animations.All(animation =>
                    bone < animation.Bones.Length && Channels(animation.Bones[bone])[channel].All(value => MathF.Abs(value - rest) <= tolerance));
            }
        }
        return skip;
    }

    // How close to the rest value a channel has to stay to count as not animated
    private const float TranslationTolerance = 1e-5f; // units
    private const float RotationTolerance = 1e-3f; // degrees
    private const float ScaleTolerance = 1e-5f;

    private static FbxTime SecondsToTime(double seconds)
    {
        var time = new FbxTime();
        time.SetSecondDouble(seconds);
        return time;
    }

    private static void WriteChannel(FbxProperty property, FbxAnimLayer layer, string channel, float[] values, double frameRate, float reduceTolerance = 0)
    {
        FbxAnimCurve curve = property.GetCurve(layer, channel, true);
        if (curve == null)
            throw new InvalidOperationException($"Couldnt create an animation curve for channel {channel}, animation layer is not part of the scene.");

        WriteKeys(curve, values, frameRate, reduceTolerance);
    }

    internal static void WriteScalar(FbxProperty property, FbxAnimLayer layer, float[] values, double frameRate, float reduceTolerance = 0)
    {
        FbxAnimCurve curve = property.GetCurve(layer, true);
        if (curve == null)
            throw new InvalidOperationException("Couldnt create an animation curve, animation layer is not part of the scene.");

        WriteKeys(curve, values, frameRate, reduceTolerance);
    }

    private static void WriteKeys(FbxAnimCurve curve, float[] values, double frameRate, float reduceTolerance)
    {
        int[]? frames = null;
        if (reduceTolerance > 0 && values.Length > 2 && !IsConstant(values))
            frames = ReduceKeys(values, reduceTolerance);

        int keyCount = frames?.Length ?? (IsConstant(values) ? 1 : values.Length);

        curve.KeyModifyBegin();
        for (int i = 0; i < keyCount; i++)
        {
            int frame = frames != null ? frames[i] : i;
            int index = curve.KeyAdd(SecondsToTime(frame / frameRate));
            curve.KeySetValue(index, values[frame]);
            curve.KeySetInterpolation(index, FbxAnimCurveDef.EInterpolationType.eInterpolationLinear);
        }
        curve.KeyModifyEnd();
    }

    /// <summary>Ramer-Douglas-Peucker on (frame, value), the frames that need a key so linear interpolation never gets further than the tolerance from the real value</summary>
    private static int[] ReduceKeys(float[] values, float tolerance)
    {
        bool[] keep = new bool[values.Length];
        keep[0] = keep[^1] = true;

        var pending = new Stack<(int First, int Last)>();
        pending.Push((0, values.Length - 1));
        while (pending.Count > 0)
        {
            (int first, int last) = pending.Pop();
            if (last - first < 2)
                continue;

            float worst = 0;
            int worstFrame = -1;
            for (int frame = first + 1; frame < last; frame++)
            {
                float t = (float)(frame - first) / (last - first);
                float error = MathF.Abs(values[first] + (values[last] - values[first]) * t - values[frame]);
                if (error > worst)
                {
                    worst = error;
                    worstFrame = frame;
                }
            }

            if (worstFrame == -1 || worst <= tolerance)
                continue;

            keep[worstFrame] = true;
            pending.Push((first, worstFrame));
            pending.Push((worstFrame, last));
        }

        List<int> frames = new();
        for (int frame = 0; frame < keep.Length; frame++)
        {
            if (keep[frame])
                frames.Add(frame);
        }

        return frames.ToArray();
    }

    private static bool IsConstant(float[] values)
    {
        for (int i = 1; i < values.Length; i++)
        {
            if (values[i] != values[0])
            {
                return false;
            }
        }
        return true;
    }
}
