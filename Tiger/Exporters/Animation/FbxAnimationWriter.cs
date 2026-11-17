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

        FbxScene scene = layer.GetScene();
        string[] components = { FbxWrapperNative.FBXSDK_CURVENODE_COMPONENT_X, FbxWrapperNative.FBXSDK_CURVENODE_COMPONENT_Y, FbxWrapperNative.FBXSDK_CURVENODE_COMPONENT_Z };
        for (int i = 0; i < skeletonNodes.Count; i++)
        {
            FbxNode node = skeletonNodes[i];
            float[][] channels = Channels(animation.Bones[i]);

            // translation, rotation, scale
            for (int group = 0; group < 3; group++)
            {
                if (skipChannels != null && skipChannels[i, group * 3] && skipChannels[i, group * 3 + 1] && skipChannels[i, group * 3 + 2])
                    continue;

                // FbxProperty.GetCurve looks the layer's curve node up among every curve node ever connected to the
                // property, one per animation already written, which made exporting quadratic in the animation count. The
                // node is created once here and the curves attached to it directly instead.
                FbxProperty property = group == 0 ? node.LclTranslation : group == 1 ? node.LclRotation : node.LclScaling;
                FbxAnimCurveNode curveNode = FbxAnimCurveNode.CreateTypedCurveNode(property, scene);
                layer.AddMember(curveNode);

                if (!property.ConnectSrcObject(curveNode))
                    throw new InvalidOperationException($"Couldnt connect the animation curve node to {property.GetNameAsCStr()}");

                string curveNodeName = curveNode.GetName();

                for (int component = 0; component < 3; component++)
                {
                    int channel = group * 3 + component;
                    if (skipChannels != null && skipChannels[i, channel])
                        continue;

                    FbxAnimCurve curve = curveNode.CreateCurve(curveNodeName, components[component]);
                    if (curve == null)
                        throw new InvalidOperationException($"Couldnt create an animation curve for channel {components[component]}");

                    WriteKeys(curve, channels[channel], animation.FrameRate, reduce ? Tolerances[channel] : 0);
                }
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
        // pure data, bones are independent so this can run in parallel (each bone writes its own data)
        Parallel.For(0, restValues.Count, bone =>
        {
            for (int channel = 0; channel < ChannelCount; channel++)
                skip[bone, channel] = true;

            foreach (FbxAnimationData animation in animations)
            {
                if (bone >= animation.Bones.Length)
                {
                    for (int channel = 0; channel < ChannelCount; channel++)
                        skip[bone, channel] = false;
                    continue;
                }

                float[][] channels = Channels(animation.Bones[bone]);
                bool anyLeft = false;
                for (int channel = 0; channel < ChannelCount; channel++)
                {
                    if (!skip[bone, channel])
                        continue;

                    float rest = restValues[bone][channel];
                    float tolerance = Tolerances[channel];
                    foreach (float value in channels[channel])
                    {
                        if (!(MathF.Abs(value - rest) <= tolerance)) // not '>' so NaN counts as animated
                        {
                            skip[bone, channel] = false;
                            break;
                        }
                    }
                    anyLeft |= skip[bone, channel];
                }

                if (!anyLeft)
                    break;
            }
        });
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

    internal static void WriteScalar(FbxProperty property, FbxAnimLayer layer, float[] values, double frameRate, float reduceTolerance = 0)
    {
        FbxAnimCurve curve = property.GetCurve(layer, true);
        if (curve == null)
            throw new InvalidOperationException("Couldnt create an animation curve, animation layer is not part of the scene.");

        WriteKeys(curve, values, frameRate, reduceTolerance);
    }

    // Key times only depend on the frame and rate, so one FbxTime per frame is shared by every curve instead of a native
    // allocation (and finalizer) per key. KeyAdd copies the time, sharing is safe. FBX isnt thread-safe so neither is this.
    private static FbxTime[] _timeCache = Array.Empty<FbxTime>();
    private static double _timeCacheRate;

    private static FbxTime FrameTime(int frame, double frameRate)
    {
        if (_timeCacheRate != frameRate)
        {
            _timeCache = Array.Empty<FbxTime>();
            _timeCacheRate = frameRate;
        }
        if (frame >= _timeCache.Length)
        {
            var grown = new FbxTime[Math.Max(frame + 1, _timeCache.Length * 2)];
            _timeCache.CopyTo(grown, 0);
            _timeCache = grown;
        }
        return _timeCache[frame] ??= SecondsToTime(frame / frameRate);
    }

    private static void WriteKeys(FbxAnimCurve curve, float[] values, double frameRate, float reduceTolerance)
    {
        bool constant = IsConstant(values);
        int[]? frames = null;
        if (reduceTolerance > 0 && values.Length > 2 && !constant)
            frames = ReduceKeys(values, reduceTolerance);

        int keyCount = frames?.Length ?? (constant ? 1 : values.Length);

        curve.KeyModifyBegin();
        for (int i = 0; i < keyCount; i++)
        {
            int frame = frames != null ? frames[i] : i;
            int index = curve.KeyAdd(FrameTime(frame, frameRate));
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
