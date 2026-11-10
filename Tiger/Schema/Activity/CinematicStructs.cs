namespace Tiger.Schema.Activity;


[SchemaStruct(TigerStrategy.DESTINY2_BEYONDLIGHT_3402, 0x8080460C, 0x190)] //0C468080, component 0x18
public struct S8080460C
{
    [SchemaField(0x10)]
    public StringHash Destination;

    [SchemaField(0x90)]
    public MapTransform Transform;

    [SchemaField(0xB8, Tag64 = true), NoLoad]
    public Entity.Entity CinematicEntity;
}

//[SchemaStruct(TigerStrategy.DESTINY2_BEYONDLIGHT_3402, 0x80805FAA, 0x1D0)] //AA5F8080, CinematicEntity component 0x10
//public struct S80805FAA
//{
//    [SchemaField(0x80)]
//    public DynamicArray<S80805FAE> Unk80;
//}

//[SchemaStruct(TigerStrategy.DESTINY2_LATEST, 0x80805FAD, 0x60)] //AD5F8080
//public struct S80805FAD
//{
//    [SchemaField(0x48)]
//    public DynamicArray<S80805FAE> Unk48;
//}

//[SchemaStruct(TigerStrategy.DESTINY2_LATEST, 0x80805FB0, 0xD0)] //B05F8080
//public struct S80805FB0
//{
//}


[SchemaStruct(TigerStrategy.DESTINY1_RISE_OF_IRON, 0x808028A1, 0x130)] //A1288080, component 0x18
[SchemaStruct(TigerStrategy.DESTINY2_SHADOWKEEP_2601, 0x80806647, 0x1A8)] //47668080, component 0x18
[SchemaStruct(TigerStrategy.DESTINY2_BEYONDLIGHT_3402, 0x80805FB7, 0x220)] //B75F8080, CinematicEntity component 0x18
public struct S80805FB7
{
    [SchemaField(0x100, TigerStrategy.DESTINY1_RISE_OF_IRON)]
    [SchemaField(0x158, TigerStrategy.DESTINY2_SHADOWKEEP_2601)]
    [SchemaField(0x1A0, TigerStrategy.DESTINY2_BEYONDLIGHT_3402)]
    [SchemaField(0x1A8, TigerStrategy.DESTINY2_LATEST)]
    public DynamicArray<S80805FAE> Scenes;
}


[SchemaStruct(TigerStrategy.DESTINY1_RISE_OF_IRON, 0x808021A9, 0x68)] // A9218080
[SchemaStruct(TigerStrategy.DESTINY2_SHADOWKEEP_2601, 0x8080664C, 0x60)] // 4C668080
[SchemaStruct(TigerStrategy.DESTINY2_BEYONDLIGHT_3402, 0x80805FAE, 0x68)]
[SchemaStruct(TigerStrategy.DESTINY2_LATEST, 0x80805FAE, 0x70)] //AE5F8080
public struct S80805FAE
{
    [SchemaField(0x50, TigerStrategy.DESTINY1_RISE_OF_IRON), NoLoad]
    [SchemaField(0x48, TigerStrategy.DESTINY2_SHADOWKEEP_2601), NoLoad]
    [SchemaField(0x48, TigerStrategy.DESTINY2_BEYONDLIGHT_3402, Tag64 = true), NoLoad] // it looks like there should be a tag64 here but its always invalid?
    [SchemaField(0x20, TigerStrategy.DESTINY2_LATEST, Tag64 = true), NoLoad]
    public Entity.Entity UnkEntity; // only used in edge of fate?

    [SchemaField(0x58, TigerStrategy.DESTINY1_RISE_OF_IRON)]
    [SchemaField(0x50, TigerStrategy.DESTINY2_SHADOWKEEP_2601)]
    [SchemaField(0x58, TigerStrategy.DESTINY2_BEYONDLIGHT_3402)]
    [SchemaField(0x30, TigerStrategy.DESTINY2_LATEST)]
    public DynamicArray<S80805FB1> Entries;
}

[SchemaStruct(TigerStrategy.DESTINY1_RISE_OF_IRON, 0x808028C9, 0x40)] // C9288080
[SchemaStruct(TigerStrategy.DESTINY2_SHADOWKEEP_2601, 0x8080664F, 0x40)] // 4F668080
[SchemaStruct(TigerStrategy.DESTINY2_BEYONDLIGHT_3402, 0x80805FB1, 0x78)]
[SchemaStruct(TigerStrategy.DESTINY2_LIGHTFALL_7366, 0x80805FB1, 0x88)]
[SchemaStruct(TigerStrategy.DESTINY2_LATEST, 0x80805FB1, 0xE0)] //B15F8080
public struct S80805FB1
{
    [SchemaField(0x28, TigerStrategy.DESTINY1_RISE_OF_IRON)]
    [SchemaField(0x30, TigerStrategy.DESTINY2_BEYONDLIGHT_3402)]
    [SchemaField(0x40, TigerStrategy.DESTINY2_LATEST)]
    public StringHash ActorHash;

    [SchemaField(TigerStrategy.DESTINY1_RISE_OF_IRON, Obsolete = true)]
    [SchemaField(0x34, TigerStrategy.DESTINY2_LIGHTFALL_7366)]
    [SchemaField(0x44, TigerStrategy.DESTINY2_LATEST)]
    public StringHash Unk44; // always 'default'?

    [SchemaField(0x2C, TigerStrategy.DESTINY1_RISE_OF_IRON)] // d1-sk unsure?
    [SchemaField(0x34, TigerStrategy.DESTINY2_BEYONDLIGHT_3402)]
    [SchemaField(0x48, TigerStrategy.DESTINY2_LIGHTFALL_7366)]
    [SchemaField(0x98, TigerStrategy.DESTINY2_LATEST)]
    public byte Unk98;
    public byte Unk99;
    public byte Unk9A;

    [SchemaField(0x30, TigerStrategy.DESTINY1_RISE_OF_IRON), NoLoad]
    [SchemaField(0x40, TigerStrategy.DESTINY2_BEYONDLIGHT_3402, Tag64 = true), NoLoad]
    [SchemaField(0x50, TigerStrategy.DESTINY2_LIGHTFALL_7366, Tag64 = true), NoLoad]
    [SchemaField(0xA0, TigerStrategy.DESTINY2_LATEST, Tag64 = true), NoLoad]
    public Entity.Entity ModelEntity; // 00006DBB7CF93645 camera, different actor hashes every time?

    [SchemaField(0x38, TigerStrategy.DESTINY1_RISE_OF_IRON), NoLoad]
    [SchemaField(0x60, TigerStrategy.DESTINY2_BEYONDLIGHT_3402, Tag64 = true), NoLoad]
    [SchemaField(0x70, TigerStrategy.DESTINY2_LIGHTFALL_7366, Tag64 = true), NoLoad]
    [SchemaField(0xC0, TigerStrategy.DESTINY2_LATEST, Tag64 = true), NoLoad]
    public Entity.Entity AnimationEntity; // holds the animations that are used by ModelEntity
}

[SchemaStruct(TigerStrategy.DESTINY1_RISE_OF_IRON, 0x80800435, 0x30)] //35048080
[SchemaStruct(TigerStrategy.DESTINY2_SHADOWKEEP_2601, 0x8080660E, 0x60)] //0E668080
[SchemaStruct(TigerStrategy.DESTINY2_BEYONDLIGHT_3402, 0x80805F6F, 0x48)] //6F5F8080
public struct S80805F6F
{
    public DynamicStruct<Entity.SSequenceNodeBase> Base;

    [SchemaField(0x24, TigerStrategy.DESTINY1_RISE_OF_IRON)]
    [SchemaField(0x3C, TigerStrategy.DESTINY2_SHADOWKEEP_2601)]
    [SchemaField(0x24, TigerStrategy.DESTINY2_BEYONDLIGHT_3402)]
    public StringHash TargetActor;
}


// Prerendered cinematics

[SchemaStruct(TigerStrategy.DESTINY2_BEYONDLIGHT_3402, 0x80805F4B, 0xC0)] //4B5F8080, component 0x18
public struct S80805F4B
{
    [SchemaField(0x50, Tag64 = true)]
    public Tag<S80805FAE> Container;
}

[SchemaStruct(TigerStrategy.DESTINY2_BEYONDLIGHT_3402, 0x80808109, 0x50)] //09818080
public struct S80808109
{
    [SchemaField(0x8)]
    public Tag<S8080810D> Container;
}

[SchemaStruct(TigerStrategy.DESTINY2_BEYONDLIGHT_3402, 0x8080810D, 0x20)] //0D818080
public struct S8080810D
{
    [SchemaField(0x8)]
    public int Width;
    public int Height;
    public int FrameCount; // unsure atm
    public float FrameRate;
    public TigerFile Cinematic; // Criware USM
    public Tag Unk1C;
}
