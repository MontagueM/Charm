using System.Collections.Concurrent;
using System.Diagnostics;
using Arithmic;
using Tiger.Schema.Entity;

namespace Tiger.Schema.Activity
{
    public struct Bubble
    {
        public string Name;
        public Tag<SBubbleDefinition> ChildMapReference;
    }

    public struct ActivityEntities
    {
        public string BubbleName;
        public string ActivityPhaseName2;
        public FileHash Hash;
        public List<FileHash> DataTables;
        public Dictionary<ulong, ActivityEntity> WorldIDs; //World ID, name/subname
    }

    public interface IActivity : ISchema
    {
        public FileHash FileHash { get; }
        public string DestinationName { get; }
        public IEnumerable<Bubble> EnumerateBubbles();
        public IEnumerable<ActivityEntities> EnumerateActivityEntities(FileHash UnkActivity = null);
        public IEnumerable<CinematicReference> EnumerateCinematics() => Enumerable.Empty<CinematicReference>();
    }

    public struct CinematicReference
    {
        public string Name;
        public string BubbleName;
        public string Destination;
        public FileHash Entity;
        public MapTransform Transform;
    }

    public struct ActivityEntity
    {
        public string Name;
        public string SubName;
    }
}


namespace Tiger.Schema.Activity.DESTINY1_RISE_OF_IRON
{
    public class Activity : Tag<SActivity_ROI>, IActivity
    {
        public FileHash FileHash => Hash;

        private string _destinationName;
        public string DestinationName
        {
            get
            {
                if (_destinationName != null)
                    return _destinationName;

                _destinationName = Helpers.SanitizeString(GetDestinationName()); ;
                return _destinationName;
            }
        }

        public Activity(FileHash hash) : base(hash)
        {
        }

        public string GetDestinationName()
        {
            string activityName = PackageResourcer.Get().GetActivityName(Hash);
            string first = activityName.Split(":")[1];

            Dictionary<FileHash, TagClassHash> activities = PackageResourcer.Get().GetD1Activities();
            foreach (KeyValuePair<FileHash, TagClassHash> activity in activities)
            {
                if (activity.Value == 0x80800616)
                {
                    Tag<SUnkActivity_ROI> tag = FileResourcer.Get().GetSchemaTag<SUnkActivity_ROI>(activity.Key);
                    if (tag.TagData.ActivityDevName == first)
                        if (GlobalStrings.Get().GetString(tag.TagData.DestinationName) == tag.TagData.DestinationName)
                            return EnumerateBubbles().Count() == 1 ? EnumerateBubbles().FirstOrDefault().Name : first;
                        else
                            return GlobalStrings.Get().GetString(tag.TagData.DestinationName);
                }
            }

            return $"{Hash}";
        }

        public IEnumerable<Bubble> EnumerateBubbles()
        {
            for (int bubbleIndex = 0; bubbleIndex < _tag.Bubbles.Count; bubbleIndex++)
            {
                S8080410A bubble = _tag.Bubbles[bubbleIndex];
                if (bubble.ChildMapReference is null)
                    continue;

                yield return new Bubble { Name = GetBubbleNameFromBubbleIndex(bubbleIndex), ChildMapReference = bubble.ChildMapReference };
            }
        }

        private string GetBubbleNameFromBubbleIndex(int index)
        {
            return GlobalStrings.Get().GetString(_tag.LocationNames.TagData.BubbleNames.First(e => e.BubbleIndex == index).BubbleName);
        }

        public IEnumerable<ActivityEntities> EnumerateActivityEntities(FileHash UnkActivity = null)
        {
            Tag<SUnkActivity_ROI> tag = FileResourcer.Get().GetSchemaTag<SUnkActivity_ROI>(UnkActivity);
            foreach (S8080060C entry in tag.TagData.Unk48)
            {
                foreach (S808006A8 entry2 in entry.Unk08)
                {
                    yield return new ActivityEntities
                    {
                        BubbleName = GlobalStrings.Get().GetString(entry2.UnkName1),
                        Hash = entry2.Unk34.Hash,
                        ActivityPhaseName2 = GlobalStrings.Get().GetString(entry2.UnkName0),
                        DataTables = CollapseResourceParent(entry2.Unk34.Hash)
                    };
                }
            }
        }

        // SUnkActivity_ROI.Unk48 -> Unk08 -> Unk34 -> Unk1C -> Unk08/Unk18/Unk28 -> Unk00 -> Unk30 -> datatable -> Entity -> component 0x18 S80805FB7 (808028A1)
        public IEnumerable<CinematicReference> EnumerateCinematics()
        {
            string activityName = PackageResourcer.Get().GetActivityName(Hash);
            if (!activityName.Contains(':'))
                return Enumerable.Empty<CinematicReference>();

            string devName = activityName.Split(':')[1];
            List<CinematicReference> all = new();
            HashSet<FileHash> seenTables = new();
            HashSet<FileHash> seenEntities = new();

            foreach (KeyValuePair<FileHash, TagClassHash> activity in PackageResourcer.Get().GetD1Activities())
            {
                if (activity.Value != 0x80800616)
                    continue;

                try
                {
                    Tag<SUnkActivity_ROI> unkActivity = FileResourcer.Get().GetSchemaTag<SUnkActivity_ROI>(activity.Key);
                    if (!unkActivity.TagData.ActivityDevName.Value.Contains(devName))
                        continue;

                    string name = PackageResourcer.Get().TryGetNamedTagName(activity.Key, out string unkName) ? unkName : devName;
                    foreach (var entry in unkActivity.TagData.Unk48)
                    {
                        foreach (var phase in entry.Unk08)
                        {
                            if (phase.Unk34 is null)
                                continue;

                            foreach (var table in GetDataTables(phase.Unk34.Hash))
                            {
                                if (!seenTables.Add(table))
                                    continue;

                                foreach (var dataEntry in FileResourcer.Get().GetSchemaTag<SMapDataTable>(table).TagData.DataEntries)
                                {
                                    var entityHash = dataEntry.Entity.Hash;
                                    if (entityHash.IsInvalid() || !seenEntities.Add(entityHash))
                                        continue;

                                    if (!IsCinematicEntity(entityHash))
                                        continue;

                                    all.Add(new CinematicReference
                                    {
                                        Name = name.Split(":")[0],
                                        BubbleName = GlobalStrings.Get().GetString(phase.UnkName1),
                                        Destination = DestinationName,
                                        Entity = entityHash,
                                        Transform = dataEntry.Transfrom
                                    });
                                }
                            }
                        }
                    }
                }
                catch (Exception e)
                {
                    Log.Warning($"Couldnt read the cinematics of activity {activity.Key}: {e.Message}");
                }
            }

            // the same activity can hold more than one
            foreach (var group in all.GroupBy(x => x.Name).Where(x => x.Count() > 1).ToList())
            {
                int number = 1;
                foreach (CinematicReference same in group.ToList())
                {
                    int index = all.IndexOf(same);
                    CinematicReference reference = all[index];
                    reference.Name = $"{reference.Name}_{number++}";
                    all[index] = reference;
                }
            }

            return all;
        }

        private static List<FileHash> GetDataTables(FileHash hash)
        {
            List<FileHash> tables = new();
            Tag<S808008F0> entry = FileResourcer.Get().GetSchemaTag<S808008F0>(hash);
            Tag<SF0088080_Child> entry2 = FileResourcer.Get().GetSchemaTag<SF0088080_Child>(entry.TagData.Unk1C);

            List<S808040D3> entries = new(entry2.TagData.Unk08);
            if (entry2.TagData.Unk18 is not null)
                entries.AddRange(entry2.TagData.Unk18);
            if (entry2.TagData.Unk28 is not null)
                entries.AddRange(entry2.TagData.Unk28);

            foreach (var resource in entries)
            {
                Tag<S8080076E> unk00 = FileResourcer.Get().GetSchemaTag<S8080076E>(resource.Unk00);
                foreach (var a in unk00.TagData.Unk30)
                {
                    if (a.Unk10 is not null && a.Unk10.TagData.DataEntries.Count > 0)
                        tables.Add(a.Unk10.Hash);
                }
            }

            return tables;
        }

        private static bool IsCinematicEntity(FileHash entityHash)
        {
            try
            {
                // only the tag, loading the whole entity would fully parse every entry
                Tag<Entity.SEntity> entity = FileResourcer.Get().GetSchemaTag<Entity.SEntity>(entityHash);
                foreach (FileHash component in entity.TagData.EntityComponents.Select(entity.GetReader(), r => r.Resource))
                {
                    EntityComponent resource = FileResourcer.Get().GetFile<EntityComponent>(component);
                    if (resource.TagData.Unk18.ResourceClassHash == 0x808028A1)
                        return true;
                }
            }
            catch
            {
                // not an entity we can read, so not a cinematic
            }

            return false;
        }

        private List<FileHash> CollapseResourceParent(FileHash hash)
        {
            ConcurrentBag<FileHash> items = new();

            Tag<S808008F0> entry = FileResourcer.Get().GetSchemaTag<S808008F0>(hash);
            Tag<SF0088080_Child> entry2 = FileResourcer.Get().GetSchemaTag<SF0088080_Child>(entry.TagData.Unk1C);
            DynamicArray<S808040D3> entries = entry2.TagData.Unk08;

            if (entry2.TagData.Unk18 is not null && entry2.TagData.Unk18.Count != 0)
                entries.AddRange(entry2.TagData.Unk18);
            if (entry2.TagData.Unk28 is not null && entry2.TagData.Unk28.Count != 0)
                entries.AddRange(entry2.TagData.Unk28);

            foreach (S808040D3 resource in entries)
            {
                Tag<S8080076E> Unk00 = FileResourcer.Get().GetSchemaTag<S8080076E>(resource.Unk00);
                foreach (S808005E9 a in Unk00.TagData.Unk30)
                {
                    if (a.Unk10 is not null && a.Unk10.TagData.DataEntries.Count > 0)
                        if (!items.Contains(a.Unk10.Hash))
                            items.Add(a.Unk10.Hash);

                    foreach (S80804222 b in a.Unk18)
                    {
                        if (!items.Contains(b.Unk00.Hash))
                            items.Add(b.Unk00.Hash);

                        // For NPCs, enemies and other AI (it's cool but not really worth adding)
                        //if (b.Unk00.TagData.EntityComponent.TagData.Unk10.GetValue(b.Unk00.TagData.EntityComponent.GetReader()) is S808007BC c)
                        //{
                        //    var d = (S808005A7)b.Unk00.TagData.EntityComponent.TagData.Unk18.GetValue(b.Unk00.TagData.EntityComponent.GetReader());
                        //    if (!items.Contains(d.Unk68.Hash))
                        //        items.Add(d.Unk68.Hash);
                        //}
                    }
                }
            }

            return items.ToList();
        }
    }
}

namespace Tiger.Schema.Activity.DESTINY2_SHADOWKEEP_2601
{
    public class Activity : Tag<SActivity_SK>, IActivity
    {
        public FileHash FileHash => Hash;
        private string _destinationName;

        public string DestinationName
        {
            get
            {
                if (_destinationName != null)
                    return _destinationName;

                _destinationName = Helpers.SanitizeString(GetDestinationName());
                return _destinationName;
            }
        }

        public Activity(FileHash hash) : base(hash)
        {
        }

        private string GetDestinationName()
        {
            ConcurrentCollections.ConcurrentHashSet<FileHash> valsChild = PackageResourcer.Get().GetAllHashes<SUnkActivity_SK>();
            string mapRoot = PackageResourcer.Get().GetActivityName(Hash);
            string first = mapRoot.Split(":")[1];

            foreach (FileHash val in valsChild)
            {
                Tag<SUnkActivity_SK> tag = FileResourcer.Get().GetSchemaTag<SUnkActivity_SK>(val);
                if (tag.TagData.ActivityDevName == first)
                    if (GlobalStrings.Get().GetString(tag.TagData.DestinationName) == tag.TagData.DestinationName)
                        return EnumerateBubbles().Count() == 1 ? EnumerateBubbles().FirstOrDefault().Name : first;
                    else
                        return GlobalStrings.Get().GetString(tag.TagData.DestinationName);
            }

            return $"{Hash}";
        }

        public IEnumerable<Bubble> EnumerateBubbles()
        {
            for (int bubbleIndex = 0; bubbleIndex < _tag.Bubbles.Count; bubbleIndex++)
            {
                S80807D53 bubble = _tag.Bubbles[bubbleIndex];
                if (bubble.MapReference is null ||
                    bubble.MapReference.TagData.ChildMapReference == null)
                {
                    continue;
                }
                yield return new Bubble { Name = GetBubbleNameFromBubbleIndex(bubbleIndex), ChildMapReference = bubble.MapReference.TagData.ChildMapReference };
            }
        }

        private string GetBubbleNameFromBubbleIndex(int index)
        {
            return GlobalStrings.Get().GetString(_tag.LocationNames.TagData.BubbleNames.First(e => e.BubbleIndex == index).BubbleName);
        }

        public IEnumerable<ActivityEntities> EnumerateActivityEntities(FileHash UnkActivity = null)
        {
            Tag<SUnkActivity_SK> tag = FileResourcer.Get().GetSchemaTag<SUnkActivity_SK>(UnkActivity);
            foreach (S8080924D entry in tag.TagData.Unk50)
            {
                foreach (S8080924F entry2 in entry.Unk08)
                {
                    if (entry2.Unk44 is null)
                        continue;

                    yield return new ActivityEntities
                    {
                        BubbleName = GlobalStrings.Get().GetString(entry2.UnkName1),
                        Hash = entry2.Unk44.Hash,
                        ActivityPhaseName2 = GlobalStrings.Get().GetString(entry2.UnkName0),
                        DataTables = CollapseResourceParent(entry2.Unk44.Hash)
                    };
                }
            }
        }

        private List<FileHash> CollapseResourceParent(FileHash hash)
        {
            ConcurrentBag<FileHash> items = new();

            Tag<S8080925B> tag = FileResourcer.Get().GetSchemaTag<DESTINY2_SHADOWKEEP_2601.S8080925B>(hash);
            if (tag.TagData.Unk14 is null)
                return items.ToList();

            List<S80809260> tables = tag.TagData.Unk14.TagData.Unk08;
            if (tag.TagData.Unk14.TagData.Unk18 != null && tag.TagData.Unk14.TagData.Unk18.Count != 0)
                tables.AddRange(tag.TagData.Unk14.TagData.Unk18);

            if (tag.TagData.Unk14.TagData.Unk28 != null && tag.TagData.Unk14.TagData.Unk28.Count != 0)
                tables.AddRange(tag.TagData.Unk14.TagData.Unk28);

            foreach (S80809260 resource in tables)
            {
                if (resource.Unk00 is null)
                    continue;
                foreach (S80809464 a in resource.Unk00.TagData.Unk38)
                {
                    foreach (S80809466 table in a.Unk08)
                    {
                        if (table.Unk00 is null || table.Unk00.TagData.DataTable is null)
                            continue;

                        if (table.Unk00.TagData.DataTable.TagData.DataEntries.Count > 0)
                        {
                            items.Add(table.Unk00.TagData.DataTable.Hash);
                        }
                    }
                }
            }
            return items.ToList();
        }

        // SUnkActivity_SK.Unk50 -> Unk08 -> Unk44 -> Unk14 -> Unk08/Unk18/Unk28 -> Unk00 -> Unk38 -> Unk08 -> DataTable -> Entity -> component 0x18 S80805FB7 (80806647)
        public IEnumerable<CinematicReference> EnumerateCinematics()
        {
            string activityName = PackageResourcer.Get().GetActivityName(Hash);
            if (!activityName.Contains(':'))
                return Enumerable.Empty<CinematicReference>();

            string devName = activityName.Split(':')[1];
            List<CinematicReference> all = new();
            HashSet<FileHash> seenTables = new();
            HashSet<FileHash> seenEntities = new();

            foreach (FileHash val in PackageResourcer.Get().GetAllHashes<SUnkActivity_SK>())
            {
                try
                {
                    Tag<SUnkActivity_SK> unkActivity = FileResourcer.Get().GetSchemaTag<SUnkActivity_SK>(val);
                    if (!unkActivity.TagData.ActivityDevName.Value.Contains(devName))
                        continue;

                    foreach (var entities in EnumerateActivityEntities(val))
                    {
                        string name = PackageResourcer.Get().TryGetNamedTagName(val, out string unkName) ? unkName : devName;

                        foreach (var table in entities.DataTables)
                        {
                            if (!seenTables.Add(table))
                                continue;

                            foreach (SMapDataEntry entry in FileResourcer.Get().GetSchemaTag<SMapDataTable>(table).TagData.DataEntries)
                            {
                                FileHash entityHash = entry.Entity.Hash;
                                if (entityHash.IsInvalid() || !seenEntities.Add(entityHash))
                                    continue;

                                if (!IsCinematicEntity(entityHash))
                                    continue;

                                all.Add(new CinematicReference
                                {
                                    Name = name.Split(":")[0],
                                    BubbleName = entities.BubbleName,
                                    Destination = DestinationName,
                                    Entity = entityHash,
                                    Transform = entry.Transfrom
                                });
                            }
                        }
                    }
                }
                catch (Exception e)
                {
                    Log.Warning($"Couldnt read the cinematics of activity {val}: {e.Message}");
                }
            }

            // the same activity can hold more than one
            foreach (var group in all.GroupBy(x => x.Name).Where(x => x.Count() > 1).ToList())
            {
                int number = 1;
                foreach (CinematicReference same in group.ToList())
                {
                    int index = all.IndexOf(same);
                    CinematicReference reference = all[index];
                    reference.Name = $"{reference.Name}_{number++}";
                    all[index] = reference;
                }
            }

            return all;
        }

        private static bool IsCinematicEntity(FileHash entityHash)
        {
            // loading the whole entity would fully parse every entry
            Tag<Entity.SEntity> entity = FileResourcer.Get().GetSchemaTag<Entity.SEntity>(entityHash);
            using TigerReader reader = entity.GetReader();
            foreach (var component in entity.TagData.EntityComponents.Select(reader, r => r.Resource))
            {
                EntityComponent resource = FileResourcer.Get().GetFile<EntityComponent>(component);
                if (resource.TagData.Unk18.ResourceClassHash == 0x80806647)
                    return true;
            }

            return false;
        }

        public List<FileHash> GetActivityDialogueTables(FileHash UnkActivity)
        {
            List<FileHash> entries = new();
            foreach (EntityComponent resource in GetActivityResources(UnkActivity))
            {
                if (resource.TagData.Unk18.GetValue(resource.GetReader()) is S80804F4C d)
                {
                    if (d.DialogueTable is null)
                        continue;
                    entries.Add(d.DialogueTable.Hash);
                }
            }
            return entries;
        }

        public List<FileHash> GetActivityDirectiveTables(FileHash UnkActivity)
        {
            List<FileHash> entries = new();
            foreach (EntityComponent resource in GetActivityResources(UnkActivity))
            {
                if (resource.TagData.Unk18.GetValue(resource.GetReader()) is S80804F54 d)
                {
                    if (d.DirectiveTable is null)
                        continue;
                    entries.Add(d.DirectiveTable.Hash);
                }
            }
            return entries;
        }

        public List<FileHash> GetActivityMusicList(FileHash UnkActivity)
        {
            List<FileHash> entries = new();
            foreach (EntityComponent resource in GetActivityResources(UnkActivity))
            {
                if (resource.TagData.Unk18.GetValue(resource.GetReader()) is S80804E8F d)
                {
                    entries.Add(resource.Hash);
                }
            }
            return entries;
        }

        private List<EntityComponent> GetActivityResources(FileHash UnkActivity)
        {
            Tag<SUnkActivity_SK> activity = FileResourcer.Get().GetSchemaTag<SUnkActivity_SK>(UnkActivity);
            List<EntityComponent> entries = new();
            foreach (DynamicArray<S8080924F>? entry in activity.TagData.Unk50.Select(x => x.Unk08))
            {
                foreach (S8080924F entry2 in entry)
                {
                    if (entry2.Unk44 is null)
                        continue;
                    Tag<S8080925B> tag = FileResourcer.Get().GetSchemaTag<S8080925B>(entry2.Unk44.Hash);
                    if (tag.TagData.Unk14 is null)
                        continue;

                    List<S80809260> tables = tag.TagData.Unk14.TagData.Unk08;
                    tables.AddRange(tag.TagData.Unk14.TagData.Unk18);
                    tables.AddRange(tag.TagData.Unk14.TagData.Unk28);

                    foreach (S80809260 entry3 in tables)
                    {
                        if (entry3.Unk00 is null)
                            continue;
                        foreach (S80809464 a in entry3.Unk00.TagData.Unk38)
                        {
                            foreach (S80809466 b in a.Unk08)
                            {
                                if (b.Unk00 is null)
                                    continue;
                                foreach (S80809B13 c in b.Unk00.TagData.Unk10)
                                {
                                    EntityComponent? resource = c.Unk00.TagData.EntityComponent;
                                    if (resource is null)
                                        continue;

                                    entries.Add(resource);
                                }
                            }
                        }
                    }
                }
            }
            return entries;
        }
    }
} // Shadowkeep launch to SK last

namespace Tiger.Schema.Activity.DESTINY2_BEYONDLIGHT_3402 // BL + all the way to Latest
{
    public class Activity : Tag<SActivity_WQ>, IActivity
    {
        public FileHash FileHash => Hash;

        private string _destinationName;
        public string DestinationName
        {
            get
            {
                if (_destinationName != null)
                    return _destinationName;

                _destinationName = Helpers.SanitizeString(GetDestinationName());
                return _destinationName;
            }
        }

        public Activity(FileHash hash) : base(hash)
        {
        }

        private string GetDestinationName()
        {
            var name = GlobalStrings.Get().GetString(_tag.LocationName);
            if (name == $"{_tag.LocationName}")
            {
                var stringContainer = FileResourcer.Get().GetSchemaTag<S80808E8B>(_tag.Destination).TagData.StringContainer;
                if (stringContainer != null && _tag.Unk50.Count != 0)
                {
                    Debug.Assert(_tag.Unk50.Count == 1);
                    name = stringContainer.GetStringFromHash(_tag.Unk50[0].BubbleName);
                }
            }

            return name;
        }

        public IEnumerable<Bubble> EnumerateBubbles()
        {
            Strings.LocalizedStrings? stringContainer = FileResourcer.Get().GetSchemaTag<S80808E8B>(_tag.Destination).TagData.StringContainer;
            foreach (S80808924 mapEntry in _tag.Unk50)
            {
                if (Strategy.CurrentStrategy == TigerStrategy.DESTINY2_BEYONDLIGHT_3402)
                {
                    if (mapEntry.Unk30 is null || mapEntry.Unk30.TagData.ChildMapReference == null)
                        continue;

                    string name = stringContainer is null ? mapEntry.BubbleName : stringContainer.GetStringFromHash(mapEntry.BubbleName);
                    if ((name.Contains("NotFound") || mapEntry.BubbleName.ToString() == name) && mapEntry.UnkBubbleName.Value is not null) // this is dumb
                        name = mapEntry.UnkBubbleName.Value;

                    yield return new Bubble
                    {
                        Name = name,
                        ChildMapReference = mapEntry.Unk30.TagData.ChildMapReference
                    };
                }
                else
                {
                    foreach (S8080891D mapReference in mapEntry.MapReferences)
                    {

                        if (mapReference.MapReference is null || mapReference.MapReference.TagData.ChildMapReference == null)
                            continue;

                        string name = stringContainer is null ? mapEntry.BubbleName : stringContainer.GetStringFromHash(mapEntry.BubbleName);
                        if ((name.Contains("NotFound") || mapEntry.BubbleName.ToString() == name)) // this is dumb
                            name = GlobalStrings.Get().GetString(mapEntry.BubbleName);

                        yield return new Bubble
                        {
                            Name = name,
                            ChildMapReference = mapReference.MapReference.TagData.ChildMapReference
                        };
                    }

                }
            }
        }

        public IEnumerable<ActivityEntities> EnumerateActivityEntities(FileHash UnkActivity = null)
        {
            Strings.LocalizedStrings? stringContainer = FileResourcer.Get().GetSchemaTag<S80808E8B>(_tag.Destination).TagData.StringContainer;
            foreach (S80808924 entry in _tag.Unk50)
            {
                foreach (S80808948 resource in entry.Unk18)
                {
                    string name = stringContainer is null ? resource.BubbleName : stringContainer.GetStringFromHash(resource.BubbleName);
                    yield return new ActivityEntities
                    {
                        BubbleName = name,
                        Hash = resource.UnkEntityReference.Hash,
                        ActivityPhaseName2 = GlobalStrings.Get().GetString(new StringHash(resource.ActivityPhaseName2.Hash32)),
                        DataTables = CollapseResourceParent(resource.UnkEntityReference.Hash),
                        WorldIDs = GetWorldIDs(resource.UnkEntityReference.Hash)
                    };
                }
            }
        }

        private List<FileHash> CollapseResourceParent(FileHash hash)
        {
            ConcurrentBag<FileHash> items = new();
            Tag<S80808E89> entry = FileResourcer.Get().GetSchemaTag<S80808E89>(hash);
            Tag<S80808EBE> Unk18 = FileResourcer.Get().GetSchemaTag<S80808EBE>(entry.TagData.Unk18.Hash);

            foreach (S80808942 resource in Unk18.TagData.EntityComponents)
            {
                if (resource.EntityComponentParent != null)
                {
                    dynamic? resourceValue = resource.EntityComponentParent.TagData.EntityComponent.TagData.Unk18.GetValue(resource.EntityComponentParent.TagData.EntityComponent.GetReader());
                    switch (resourceValue)
                    {
                        case S808092D8:
                            var tag = (S808092D8)resourceValue;
                            if (tag.Unk84 is not null && tag.Unk84.TagData.DataEntries.Count > 0)
                            {
                                items.Add(tag.Unk84.Hash);
                            }
                            break;

                        case S80808CEF:
                            var tag2 = (S80808CEF)resourceValue;
                            if (tag2.Unk58 is not null && tag2.Unk58.TagData.DataEntries.Count > 0)
                            {
                                items.Add(tag2.Unk58.Hash);
                            }
                            break;
                    }
                }
            }

            return items.ToList();
        }

        /// <summary>
        /// Activity.Unk40 -> Unk38 -> UnkEntityReference -> Unk18 -> EntityComponents -> component 0x18 S8080460C -> CinematicEntity
        /// </summary>
        public IEnumerable<CinematicReference> EnumerateCinematics()
        {
            Strings.LocalizedStrings? stringContainer = FileResourcer.Get().GetSchemaTag<S80808E8B>(_tag.Destination).TagData.StringContainer; ;
            string? devName = PackageResourcer.Get().TryGetNamedTagName(Hash, out string activityName) && !string.IsNullOrWhiteSpace(activityName)
                ? activityName.Split('.').Last()
                : null;

            List<CinematicReference> all = new();
            HashSet<uint> seen = new();
            foreach (var phase in _tag.Unk40)
            {
                foreach (var bubble in phase.Unk38)
                {
                    if (bubble.UnkEntityReference is null)
                        continue;

                    string bubbleName = stringContainer is null ? bubble.BubbleName : stringContainer.GetStringFromHash(bubble.BubbleName);

                    List<CinematicReference> found = new();
                    try
                    {
                        Tag<S80808EBE> components = FileResourcer.Get().GetSchemaTag<S80808EBE>(bubble.UnkEntityReference.TagData.Unk18.Hash);
                        foreach (var resource in components.TagData.EntityComponents)
                        {
                            EntityComponent? component = resource.EntityComponentParent?.TagData.EntityComponent;
                            if (component is null)
                                continue;

                            using TigerReader reader = component.GetReader();
                            if (component.TagData.Unk18.GetValue(reader) is not S8080460C cinematic || cinematic.CinematicEntity is null)
                                continue;

                            if (cinematic.CinematicEntity.Hash.IsInvalid() || !seen.Add(cinematic.CinematicEntity.Hash))
                                continue;

                            string destination = GlobalStrings.Get().GetString(cinematic.Destination);

                            found.Add(new CinematicReference
                            {
                                Name = devName ?? (destination == cinematic.Destination.ToString() ? bubbleName : destination),
                                BubbleName = bubbleName,
                                Destination = destination,
                                Entity = cinematic.CinematicEntity.Hash,
                                Transform = cinematic.Transform
                            });
                        }
                    }
                    catch (Exception e)
                    {
                        Log.Warning($"Couldnt read the cinematics of bubble {bubbleName}: {e.Message}");
                    }

                    all.AddRange(found);
                }
            }

            if (devName is not null && all.Count > 1)
            {
                for (int i = 0; i < all.Count; i++)
                {
                    CinematicReference reference = all[i];
                    reference.Name = $"{devName}_{i + 1}";
                    all[i] = reference;
                }
            }

            return all;
        }

        private Dictionary<ulong, ActivityEntity> GetWorldIDs(FileHash hash)
        {
            Dictionary<ulong, ActivityEntity> items = new();
            Dictionary<uint, string> strings = new();
            Tag<S80808E89> entry = FileResourcer.Get().GetSchemaTag<S80808E89>(hash);
            Tag<S80808EBE> Unk18 = FileResourcer.Get().GetSchemaTag<S80808EBE>(entry.TagData.Unk18.Hash);

            foreach (S80808942 resource in Unk18.TagData.EntityComponents)
            {
                if (resource.EntityComponentParent != null)
                {
                    dynamic? resourceValue = resource.EntityComponentParent.TagData.EntityComponent.TagData.Unk18.GetValue(resource.EntityComponentParent.TagData.EntityComponent.GetReader());
                    switch (resourceValue)
                    {
                        //This is kinda dumb 
                        case S80804695:
                        case S80809826:
                        case S8080416F:
                        case S808098EF:
                        case S80808CF8:
                        case S808098FA:
                            if (resource.EntityComponentParent.TagData.EntityComponent.TagData.UnkHash80 != null)
                            {
                                Tag<S8080906B> unk80 = FileResourcer.Get().GetSchemaTag<S8080906B>(resource.EntityComponentParent.TagData.EntityComponent.TagData.UnkHash80.Hash);
                                foreach (S80809D02 a in unk80.TagData.Unk08)
                                {
                                    if (a.Unk00.Value?.Name.Value is not null)
                                    {
                                        strings.TryAdd(Helpers.Fnv1a32(a.Unk00.Value.Value.Name.Value), a.Unk00.Value.Value.Name.Value);
                                    }
                                }
                                foreach (var worldid in resourceValue.Unk58)
                                {
                                    if (strings.ContainsKey(worldid.FNVHash.Hash32) && strings.Any(kv => kv.Key == worldid.FNVHash.Hash32))
                                    {
                                        ActivityEntity ent = new();
                                        if (strings.ContainsKey(resourceValue.FNVHash.Hash32))
                                        {
                                            ent.Name = strings[worldid.FNVHash.Hash32];
                                            ent.SubName = strings[resourceValue.FNVHash.Hash32];
                                            items.TryAdd(worldid.WorldID, ent);
                                        }
                                        else
                                        {
                                            ent.Name = strings[worldid.FNVHash.Hash32];
                                            ent.SubName = "";
                                            items.TryAdd(worldid.WorldID, ent);
                                        }
                                    }
                                }
                            }
                            break;
                        default:
                            break;
                    }
                }
            }
            return items;
        }
    }
}
