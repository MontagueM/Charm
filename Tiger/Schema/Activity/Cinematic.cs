using Arithmic;
using Tiger.Schema.Entity;

namespace Tiger.Schema.Activity;

public class CinematicActor
{
    public uint ActorHash;
    public FileHash? ModelEntity;
    public FileHash? AnimationEntity;

    public bool IsCamera;
    public bool Plays = true;
    public double Start;
    public double Duration;
    public StringHash? ID;
    public byte Unk98, Unk99, Unk9A;

    public Animation.Animation? Clip;
    public EntityRuntimeRig? Rig;

    public string DisplayName => $"{ActorHash:X8}";
}

public class CinematicCameraCut
{
    public uint ActorHash;
    public double Start;
    public double Duration;
}

public class CinematicScene
{
    public int Index;
    public FileHash? SequencerEntity;

    public double Seconds;
    public double StartSeconds;

    public int StartFrame;
    public int FrameCount;
    public List<CinematicActor> Actors = new();
    public List<CinematicCameraCut> CameraCuts = new();
}

public class Cinematic
{
    public const double FrameRate = 30;

    private static uint ActorAnimationClass => Strategy.IsD1() ? 0x8080083C : Strategy.IsPreBL() ? 0x80806615 : 0x80805F76;
    private static uint CameraClass => Strategy.IsD1() ? 0x808004DE : Strategy.IsPreBL() ? 0x80806613 : 0x80805F74;
    private static uint CameraCutClass => Strategy.IsD1() ? 0x80800435 : Strategy.IsPreBL() ? 0x8080660E : 0x80805F6F;

    private static DynamicArray<S808091F1> Events(S80808179 sequence) => Strategy.IsD1() ? sequence.D1Array3 : sequence.Array2;

    public FileHash Hash { get; }
    public string Name { get; }
    public List<CinematicScene> Scenes { get; } = new();
    public MapTransform? Transform { get; private set; }

    public Dictionary<FileHash, List<Animation.Animation>> EntityClips { get; } = new();
    public double Seconds => Scenes.Count == 0 ? 0 : Scenes[^1].StartSeconds + Scenes[^1].Seconds;
    public int TotalFrames => Scenes.Count == 0 ? 0 : Scenes[^1].StartFrame + Scenes[^1].FrameCount;

    private Cinematic(FileHash hash, string name)
    {
        Hash = hash;
        Name = name;
    }

    public static Cinematic? Load(FileHash entityHash, string name, MapTransform? transform = null)
    {
        Entity.Entity entity = FileResourcer.Get().GetFile<Entity.Entity>(entityHash).EnsureLoaded();
        S80805FB7? data = entity.GetCinematic();
        if (data is null)
        {
            Log.Warning($"Entity {entityHash} has no cinematic component");
            return null;
        }

        Cinematic cinematic = new(entityHash, name) { Transform = transform };
        int index = 0;

        foreach (var sceneData in data.Value.Scenes)
        {
            CinematicScene scene = new() { Index = index++ };
            if (sceneData.UnkEntity is not null && !sceneData.UnkEntity.Hash.IsInvalid())
                scene.SequencerEntity = sceneData.UnkEntity.Hash;

            foreach (var entry in sceneData.Entries)
            {
                scene.Actors.Add(new CinematicActor
                {
                    ActorHash = entry.ActorHash.Hash32,
                    ModelEntity = entry.ModelEntity is not null && !entry.ModelEntity.Hash.IsInvalid() ? entry.ModelEntity.Hash : null,
                    AnimationEntity = entry.AnimationEntity is not null && !entry.AnimationEntity.Hash.IsInvalid() ? entry.AnimationEntity.Hash : null,
                    Unk98 = entry.Unk98,
                    Unk99 = entry.Unk99,
                    Unk9A = entry.Unk9A,
                    ID = entry.Unk44 is not null && entry.Unk44.IsValid() ? new StringHash(entry.Unk44.Hash32) : null,
                });
            }

            ReadSequencer(scene);
            cinematic.Scenes.Add(scene);
        }

        // pre eof
        if (cinematic.Scenes.Any(x => x.SequencerEntity is null))
            LinkOwnSequencers(entity, cinematic.Scenes);

        Dictionary<FileHash, List<Animation.Animation>> entityClips = new();
        Dictionary<FileHash, int> clipEntities = new();

        // no animation entity means play the animations on the entity itself
        foreach (var actor in cinematic.Scenes.SelectMany(x => x.Actors).Where(x => x.AnimationEntity is null && x.ModelEntity is not null))
        {
            var model = actor.ModelEntity!;
            if (!entityClips.TryGetValue(model, out List<Animation.Animation>? own))
                entityClips[model] = own = ReadClips(model);

            if (own.Count > 0)
                actor.AnimationEntity = model;
        }

        foreach (var animationEntity in cinematic.Scenes.SelectMany(x => x.Actors).Select(x => x.AnimationEntity).OfType<FileHash>().Distinct())
        {
            var clips = ReadClips(animationEntity);
            entityClips[animationEntity] = clips;

            foreach (var clip in clips)
                clipEntities[clip.Hash] = clipEntities.GetValueOrDefault(clip.Hash) + 1;
        }

        double start = 0;
        foreach (var scene in cinematic.Scenes)
        {
            Dictionary<FileHash, int> taken = new();
            foreach (var actor in scene.Actors)
            {
                int ordinal = 0;
                if (actor.AnimationEntity is not null)
                {
                    ordinal = taken.GetValueOrDefault(actor.AnimationEntity);
                    taken[actor.AnimationEntity] = ordinal + 1;
                }

                ResolveClip(actor, ordinal, actor.AnimationEntity is not null && entityClips.TryGetValue(actor.AnimationEntity, out List<Animation.Animation>? clips) ? clips : new(), clipEntities, scene.Seconds);
            }

            // no sequencer, the scene is as long as the longest clip?
            if (scene.Seconds <= 0)
            {
                foreach (var actor in scene.Actors.Where(x => x.Clip is not null))
                {
                    actor.Clip!.LoadAnimation();
                    scene.Seconds = Math.Max(scene.Seconds, actor.Clip.FrameCount / FrameRate);
                }
            }

            foreach (var actor in scene.Actors)
            {
                if (actor.Duration <= 0 || actor.Duration > scene.Seconds - actor.Start)
                    actor.Duration = Math.Max(0, scene.Seconds - actor.Start);
            }

            scene.StartSeconds = start;
            scene.StartFrame = (int)Math.Round(start * FrameRate);
            start += scene.Seconds;
            scene.FrameCount = Math.Max(1, (int)Math.Round(start * FrameRate) - scene.StartFrame);
        }

        foreach ((FileHash owner, List<Animation.Animation> ownerClips) in entityClips)
            cinematic.EntityClips[owner] = ownerClips;

        return cinematic;
    }

    private static List<Animation.Animation> ReadClips(FileHash animationEntityHash)
    {
        List<Animation.Animation> clips = new();
        try
        {
            Entity.Entity animationEntity = FileResourcer.Get().GetFile<Entity.Entity>(animationEntityHash).EnsureLoaded();
            foreach (var animations in animationEntity.Animations ?? new())
            {
                animations.GetAllAnimations();
                foreach (var clip in animations.AnimationTags)
                {
                    if (clip is not null && !clips.Any(x => x.Hash == clip.Hash))
                        clips.Add(clip);
                }
            }
        }
        catch (Exception e)
        {
            Log.Warning($"Couldnt read clips of animation entity {animationEntityHash}: {e.Message}");
        }

        return clips;
    }

    private static void ResolveClip(CinematicActor actor, int ordinal, List<Animation.Animation> clips, Dictionary<FileHash, int> clipEntities, double sceneSeconds)
    {
        actor.Clip = null;
        actor.Rig = null;
        if (actor.AnimationEntity is null || clips.Count == 0)
            return;

        try
        {
            Entity.Entity animationEntity = FileResourcer.Get().GetFile<Entity.Entity>(actor.AnimationEntity).EnsureLoaded();
            actor.Rig = animationEntity.RuntimeRig;

            foreach (var animations in animationEntity.Animations ?? new())
            {
                if ((actor.Unk9A != 0xFF ? animations.GetAnimatedRowClip(actor.Unk9A) : animations.GetNamedRowClip(actor.ActorHash)) is { } row)
                {
                    actor.Clip = row;
                    return;
                }
            }

            if (clips.Count == 1)
            {
                actor.Clip = clips[0];
                return;
            }

            var own = clips.Where(x => clipEntities.GetValueOrDefault(x.Hash) <= 1).ToList();
            if (own.Count > 0)
            {
                if (own.Count > 1 && sceneSeconds > 0)
                {
                    var fitting = own.Where(x =>
                    {
                        x.LoadAnimation();
                        return Math.Abs(x.FrameCount - sceneSeconds * FrameRate) <= 1.5;
                    }).ToList();

                    if (fitting.Count > 0)
                        own = fitting;
                }

                actor.Clip = own[Math.Min(ordinal, own.Count - 1)];
                return;
            }

            List<Animation.Animation> candidates = clips;
            if (actor.ID is not null)
            {
                foreach (var animations in animationEntity.Animations ?? new())
                {
                    try
                    {
                        Dictionary<FileHash, List<string>>? tagged = animations.GetWeaponAnimations(actor.ID);
                        List<Animation.Animation> byTag = tagged is null ? new() : candidates.Where(x => tagged.ContainsKey(x.Hash)).ToList();
                        if (byTag.Count > 0)
                        {
                            candidates = byTag;
                            break;
                        }
                    }
                    catch (Exception e)
                    {
                        Log.Debug($"Couldnt find animation entity {animationEntity.Hash} with id {actor.ID}: {e.Message}");
                    }
                }
            }

            actor.Clip = candidates.Count == 1 ? candidates[0] : ClosestToLength(candidates, sceneSeconds);
        }
        catch (Exception e)
        {
            Log.Warning($"Couldnt read animation of actor {actor.DisplayName} ({actor.AnimationEntity}): {e.Message}");
        }
    }

    private static Animation.Animation? ClosestToLength(List<Animation.Animation> candidates, double seconds)
    {
        Animation.Animation? best = null;
        double bestDifference = double.MaxValue;
        foreach (var candidate in candidates)
        {
            try
            {
                candidate.LoadAnimation();
            }
            catch (Exception e)
            {
                Log.Debug($"Couldnt load clip {candidate.Hash}: {e.Message}");
                continue;
            }

            double difference = seconds > 0 ? Math.Abs(candidate.FrameCount / FrameRate - seconds) : 0;
            if (difference < bestDifference)
            {
                best = candidate;
                bestDifference = difference;
            }
        }

        return best ?? candidates[0];
    }

    private static void ReadSequencer(CinematicScene scene)
    {
        if (scene.SequencerEntity is null)
            return;

        try
        {
            Entity.Entity sequencer = FileResourcer.Get().GetFile<Entity.Entity>(scene.SequencerEntity).EnsureLoaded();
            foreach (var componentHash in sequencer.Components)
            {
                if (ReadSequence(scene, componentHash))
                    return;
            }
        }
        catch (Exception e)
        {
            Log.Warning($"Couldnt read sequencer {scene.SequencerEntity} of cinematic scene {scene.Index}: {e}");
        }
    }

    private static void LinkOwnSequencers(Entity.Entity entity, List<CinematicScene> scenes)
    {
        List<(FileHash Component, HashSet<uint> Actors)> sequencers = new();
        foreach (var componentHash in entity.Components)
        {
            try
            {
                if (ReadSequencerActors(componentHash) is { } actors)
                    sequencers.Add((componentHash, actors));
            }
            catch (Exception e)
            {
                Log.Warning($"Couldnt read component {componentHash} of cinematic entity {entity.Hash}: {e.Message}");
            }
        }

        if (sequencers.Count == 0)
            return;

        foreach (var scene in scenes.Where(x => x.SequencerEntity is null))
        {
            var hashes = scene.Actors.Select(x => x.ActorHash).ToHashSet();
            var scores = sequencers.Select(x => hashes.Count(x.Actors.Contains)).ToArray();
            var best = scores.Max();

            int pick;
            if (scene.Index < sequencers.Count && (scores[scene.Index] == best || best == 0))
                pick = scene.Index;
            else
                pick = best > 0 ? Array.IndexOf(scores, best) : -1;

            if (pick == -1)
            {
                Log.Warning($"No sequencer of cinematic entity {entity.Hash} names the actors of scene {scene.Index}");
                continue;
            }

            try
            {
                if (ReadSequence(scene, sequencers[pick].Component))
                    scene.SequencerEntity = entity.Hash;
            }
            catch (Exception e)
            {
                Log.Warning($"Couldnt read sequencer {sequencers[pick].Component} of cinematic scene {scene.Index}: {e}");
            }
        }
    }

    private static HashSet<uint>? ReadSequencerActors(FileHash componentHash)
    {
        EntityComponent component = FileResourcer.Get().GetFile<EntityComponent>(componentHash);
        using TigerReader reader = component.GetReader();
        if (component.TagData.Unk18.GetValue(reader, false) is not S80808179 || component.TagData.Unk18.GetValue(reader) is not S80808179 sequence)
            return null;

        HashSet<uint> actors = new();
        foreach (var node in Events(sequence))
        {
            if (node.Unk10 is null || (node.Unk10.ResourceClassHash != ActorAnimationClass && node.Unk10.ResourceClassHash != CameraClass))
                continue;

            actors.Add(ReadBase(reader, node).Name.Hash32);
        }

        return actors;
    }

    private static bool ReadSequence(CinematicScene scene, FileHash componentHash)
    {
        EntityComponent component = FileResourcer.Get().GetFile<EntityComponent>(componentHash);
        using TigerReader reader = component.GetReader();

        if (component.TagData.Unk18.GetValue(reader, false) is not S80808179 || component.TagData.Unk18.GetValue(reader) is not S80808179 sequence)
            return false;

        foreach (var segment in sequence.Array1)
        {
            if (segment.Unk10 is null || segment.Unk10.ResourceClassHash == TigerHash.InvalidHash32)
                continue;

            var segmentBase = ReadBase(reader, segment);
            if (segmentBase.ParentIndex == -1 && segmentBase.Duration < 100000)
                scene.Seconds = Math.Max(scene.Seconds, segmentBase.Duration);
        }

        Dictionary<uint, CinematicActor> actors = scene.Actors.GroupBy(x => x.ActorHash).ToDictionary(x => x.Key, x => x.First());
        HashSet<uint> played = new();
        List<CinematicCameraCut> cuts = new();

        foreach (var node in Events(sequence))
        {
            if (node.Unk10 is null || node.Unk10.ResourceClassHash == TigerHash.InvalidHash32)
                continue;

            var nodeClass = node.Unk10.ResourceClassHash;
            var nodeBase = ReadBase(reader, node);
            var name = nodeBase.Name.Hash32;
            float start = nodeBase.StartTime, duration = nodeBase.Duration;

            if (nodeClass == CameraCutClass)
            {
                if (node.Unk10.GetValue(reader) is S80805F6F cut)
                    cuts.Add(new CinematicCameraCut { ActorHash = cut.TargetActor.Hash32, Start = Math.Max(0, start), Duration = duration >= 100000 ? 0 : duration });

                continue;
            }

            if ((nodeClass != ActorAnimationClass && nodeClass != CameraClass) || !actors.ContainsKey(name))
                continue;

            foreach (var same in scene.Actors.Where(x => x.ActorHash == name))
            {
                same.IsCamera = nodeClass == CameraClass;
                same.Start = Math.Max(0, start);
                same.Duration = duration >= 100000 ? 0 : duration;
                played.Add(name);
            }
        }

        scene.CameraCuts = cuts.Where(x => actors.ContainsKey(x.ActorHash)).OrderBy(x => x.Start).ToList();

        if (played.Count > 0)
        {
            foreach (var actor in scene.Actors)
                actor.Plays = played.Contains(actor.ActorHash);
        }

        return true;
    }

    // can be multiple different structs, but they all have the same base
    private static SSequenceNodeBase ReadBase(TigerReader reader, S808091F1 node)
    {
        reader.Seek(node.Unk10.AbsoluteOffset, SeekOrigin.Begin);
        return reader.ReadSchemaStruct<SSequenceNodeBase>();
    }
}
