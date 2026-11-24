using Arithmic;
using Newtonsoft.Json;
using Tiger.Schema;
using Tiger.Schema.Activity;
using Tiger.Schema.Animation;
using Tiger.Schema.Entity;

namespace Tiger.Exporters;

public class CinematicClipPlacement
{
    public Tiger.Schema.Animation.Animation Clip { get; init; } = null!;

    public EntityRuntimeRig? Rig { get; init; }
    public int StartFrame { get; init; }
    public int FrameCount { get; init; }
    public int ClipStartFrame { get; init; }
}

public class CinematicExportData
{
    public const uint CameraKey = 0xCA3E0001;

    public Cinematic Cinematic { get; init; } = null!;
    public int TotalFrames { get; init; }
    public Dictionary<uint, List<CinematicClipPlacement>> Placements { get; } = new();

    public float[] FocalLength { get; set; } = Array.Empty<float>();
    public float[]? FocusDistance { get; set; }
    public float[]? FStop { get; set; }
}

public static class CinematicExporter
{
    public static string Export(Cinematic cinematic, string? name = null, string? overridePath = null)
    {
        ConfigSubsystem config = ConfigSubsystem.Get();
        string sanitizedName = Helpers.SanitizeString(name ?? cinematic.Name);
        string savePath = (overridePath ?? config.GetExportSavePath()) + $"/Cinematics/{sanitizedName}";
        Directory.CreateDirectory(savePath);

        Log.Info($"Exporting cinematic {sanitizedName}");

        CinematicExportData data = new() { Cinematic = cinematic, TotalFrames = cinematic.TotalFrames + 1 };
        Dictionary<uint, FileHash> models = new();
        foreach (CinematicScene scene in cinematic.Scenes)
        {
            int sceneEnd = scene.StartFrame + scene.FrameCount;
            foreach ((CinematicActor camera, int cutStart, int cutEnd) in CameraShots(scene))
            {
                if (camera.Clip is null || camera.ModelEntity is null)
                    continue;

                models.TryAdd(CinematicExportData.CameraKey, camera.ModelEntity);
                if (!data.Placements.TryGetValue(CinematicExportData.CameraKey, out List<CinematicClipPlacement>? cameraPlacements))
                    data.Placements[CinematicExportData.CameraKey] = cameraPlacements = new();

                cameraPlacements.Add(new CinematicClipPlacement
                {
                    Clip = camera.Clip,
                    Rig = camera.Rig,
                    StartFrame = cutStart,
                    FrameCount = Math.Max(1, cutEnd - cutStart + 1),
                    ClipStartFrame = cutStart - scene.StartFrame,
                });
            }

            foreach (CinematicActor actor in scene.Actors)
            {
                if (!actor.Plays || actor.ModelEntity is null)
                    continue;

                if (actor.IsCamera)
                    continue;

                uint key = actor.ActorHash;
                models.TryAdd(key, actor.ModelEntity);

                if (actor.Clip is null)
                    continue;

                int start = scene.StartFrame + (int)Math.Round(actor.Start * Cinematic.FrameRate);
                int end = Math.Min(sceneEnd, start + (int)Math.Round(actor.Duration * Cinematic.FrameRate));
                if (!data.Placements.TryGetValue(key, out List<CinematicClipPlacement>? placements))
                    data.Placements[key] = placements = new();

                placements.Add(new CinematicClipPlacement { Clip = actor.Clip, Rig = actor.Rig, StartFrame = start, FrameCount = Math.Max(1, end - start + 1) });
            }
        }

        if (models.Count == 0)
        {
            Log.Warning($"Cinematic {sanitizedName} has no actors with an animation to export");
            return savePath;
        }

        ExporterScene exporterScene = Exporter.Get().CreateScene(sanitizedName, ExportType.Cinematic, DataExportType.Individual, exportAnims: false);
        exporterScene.MeshName = sanitizedName;
        exporterScene.Cinematic = data;

        Dictionary<FileHash, List<DynamicMeshPart>> loadedParts = new();
        foreach ((uint key, FileHash modelHash) in models)
        {
            try
            {
                Entity model = FileResourcer.Get().GetFile<Entity>(modelHash).EnsureLoaded();
                if (model.Skeleton is null && !model.HasGeometry())
                {
                    Log.Warning($"Skipping cinematic actor {key:X8}, entity {modelHash} has no skeleton or geometry");
                    data.Placements.Remove(key);
                    continue;
                }

                if (!loadedParts.TryGetValue(modelHash, out List<DynamicMeshPart>? parts))
                {
                    parts = model.FilterPartsByState(model.Load(ExportDetailLevel.MostDetailed));

                    loadedParts[modelHash] = parts;
                    model.SaveMaterialsFromParts(exporterScene, parts);
                    model.SaveTexturePlates(savePath);
                }

                ExporterEntity exporterEntity = exporterScene.AddEntity(model, parts, model.Skeleton?.GetBoneNodes() ?? new List<BoneNode>(), useGivenEnt: true);
                exporterEntity.ActorHash = key;
                if (key != CinematicExportData.CameraKey)
                {
                    string actorName = GlobalStrings.Get().GetString(key);
                    exporterEntity.ActorName = string.IsNullOrEmpty(actorName) ? $"{key:X8}" : actorName;
                }
            }
            catch (Exception e)
            {
                Log.Error($"Couldnt export cinematic actor {key:X8} ({modelHash}): {e}");
                data.Placements.Remove(key);
            }
        }

        BuildCameraTrack(data);
        WriteTimeline(cinematic, data, savePath, sanitizedName);
        Exporter.Get().Export(savePath);

        Log.Info($"Exported cinematic {sanitizedName} to {savePath.Replace('\\', '/')}/");
        return savePath;
    }

    public static IEnumerable<(CinematicActor Camera, int Start, int End)> CameraShots(CinematicScene scene)
    {
        int sceneEnd = scene.StartFrame + scene.FrameCount;
        var cameras = scene.Actors.Where(x => x.IsCamera && x.Plays).ToList();
        if (cameras.Count == 0)
            yield break;

        if (scene.CameraCuts.Count == 0)
        {
            yield return (cameras[0], scene.StartFrame, sceneEnd);
            yield break;
        }

        for (int i = 0; i < scene.CameraCuts.Count; i++)
        {
            var cut = scene.CameraCuts[i];
            var camera = cameras.FirstOrDefault(x => x.ActorHash == cut.ActorHash) ?? cameras[0];
            int start = scene.StartFrame + (int)Math.Round(cut.Start * Cinematic.FrameRate);
            int end = cut.Duration > 0 ? start + (int)Math.Round(cut.Duration * Cinematic.FrameRate) : sceneEnd;
            end = Math.Min(end, sceneEnd);

            if (i + 1 < scene.CameraCuts.Count)
                end = Math.Min(end, scene.StartFrame + (int)Math.Round(scene.CameraCuts[i + 1].Start * Cinematic.FrameRate));

            yield return (camera, start, end);
        }
    }


    public const float SensorWidth = 24.89f;
    public const float SensorHeight = SensorWidth * 24 / 36;
    private const float DefaultFocalLength = 35;
    private const float NoDepthOfFieldFocus = 100;
    private const float NoDepthOfFieldFStop = 64;

    private static void BuildCameraTrack(CinematicExportData data)
    {
        if (!data.Placements.TryGetValue(CinematicExportData.CameraKey, out List<CinematicClipPlacement>? placements))
            return;

        int total = data.TotalFrames;
        float[] focal = NaNs(total), near = NaNs(total), far = NaNs(total);
        foreach (CinematicClipPlacement placement in placements.OrderBy(x => x.StartFrame))
        {
            CameraTracks? tracks = placement.Clip.TryReadCamera();
            if (tracks == null)
                continue;

            int frames = Math.Min(placement.FrameCount, total - placement.StartFrame);
            for (int f = 0; f < frames; f++)
            {
                int clipFrame = placement.ClipStartFrame + f;
                if (tracks.FocalLength(clipFrame) is > 0 and < 2000 and float focalLength)
                    focal[placement.StartFrame + f] = focalLength;

                bool blurs = tracks.NearBlurAmount(clipFrame) is > 0 || tracks.FarBlurAmount(clipFrame) is > 0;
                if (blurs && tracks.SharpNear(clipFrame) is > 0 and float sharpNear && tracks.SharpFar(clipFrame) is > 0 and float sharpFar && sharpFar > sharpNear * 1.02)
                {
                    near[placement.StartFrame + f] = sharpNear;
                    far[placement.StartFrame + f] = sharpFar;
                }
            }
        }

        data.FocalLength = Held(focal, DefaultFocalLength);

        if (near.All(float.IsNaN))
            return;

        data.FocusDistance = new float[total];
        data.FStop = new float[total];
        int blurred = 0;
        for (int f = 0; f < total; f++)
        {
            if (float.IsNaN(near[f]) || float.IsNaN(far[f]))
            {
                (data.FocusDistance[f], data.FStop[f]) = (NoDepthOfFieldFocus, NoDepthOfFieldFStop);
                continue;
            }

            (data.FocusDistance[f], data.FStop[f]) = GetCamInfo(data.FocalLength[f], near[f], far[f]);
            blurred++;
        }
    }


    private static (float FocusDistance, float FStop) GetCamInfo(float focalLength, float near, float far)
    {
        float focusDistance = near * far * 2 / (near + far);
        float circleOfConfusion = MathF.Sqrt(SensorWidth * SensorWidth + SensorHeight * SensorHeight) / 1500;

        float hyperfocal = far > near ? near * far * 2 / (far - near) : float.MaxValue;
        float fStop = focalLength * focalLength / (hyperfocal * 1000) / circleOfConfusion;
        return (focusDistance, Math.Clamp(fStop, 0.1f, 64));
    }

    private static float[] NaNs(int count)
    {
        float[] values = new float[count];
        Array.Fill(values, float.NaN);
        return values;
    }

    private static float[] Held(float[] values, float fallback)
    {
        float last = values.Any(x => !float.IsNaN(x)) ? values.First(x => !float.IsNaN(x)) : fallback;
        for (int i = 0; i < values.Length; i++)
        {
            if (float.IsNaN(values[i]))
                values[i] = last;
            else
                last = values[i];
        }

        return values;
    }

    private static HashSet<uint> PlayerNames = new[] { "pla", "player" }
        .Concat(Enumerable.Range(0, 10).Select(x => $"pla{x}"))
        .Concat(Enumerable.Range(0, 10).Select(x => $"player{x}"))
        .Select(x => Helpers.Fnv1a32(x))
        .ToHashSet();

    private static void WriteTimeline(Cinematic cinematic, CinematicExportData data, string savePath, string name)
    {
        var timeline = new
        {
            Name = name,
            Entity = cinematic.Hash.ToString(),
            FrameRate = Cinematic.FrameRate,
            Seconds = cinematic.Seconds,
            TotalFrames = cinematic.TotalFrames,
            SensorWidth,
            SensorHeight,

            Transform = cinematic.Transform is { } transform ? new
            {
                Translation = new[] { transform.Translation.X, transform.Translation.Y, transform.Translation.Z },
                Rotation = new[] { transform.Rotation.X, transform.Rotation.Y, transform.Rotation.Z, transform.Rotation.W },
            } : null,

            Camera = data.FocusDistance == null || data.FStop == null ? null : new
            {
                FocalLength = data.FocalLength.Select(x => MathF.Round(x, 3)).ToList(),
                FocusDistance = data.FocusDistance.Select(x => MathF.Round(x, 4)).ToList(),
                FStop = data.FStop.Select(x => MathF.Round(x, 3)).ToList(),
            },
            Scenes = cinematic.Scenes.Select(scene => new
            {
                scene.Index,
                scene.StartFrame,
                scene.FrameCount,
                scene.Seconds,
                Sequencer = scene.SequencerEntity?.ToString(),
                CameraCuts = scene.CameraCuts.Select(cut => new { Actor = $"{cut.ActorHash:X8}", cut.Start, cut.Duration }).ToList(),
                Actors = scene.Actors.Select(actor => new
                {
                    Actor = GlobalStrings.Get().GetString(actor.ActorHash),
                    actor.IsCamera,
                    IsPlayer = !actor.IsCamera && PlayerNames.Contains(actor.ActorHash),
                    actor.Plays,
                    actor.Start,
                    actor.Duration,
                    Model = actor.ModelEntity?.ToString(),
                    AnimationEntity = actor.AnimationEntity?.ToString(),
                    Clip = actor.Clip?.Hash.ToString(),
                }).ToList()

            }).ToList()
        };

        File.WriteAllText($"{savePath}/{name}_timeline.json", JsonConvert.SerializeObject(timeline, Formatting.Indented));
    }
}
