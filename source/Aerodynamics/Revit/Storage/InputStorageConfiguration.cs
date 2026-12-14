using Autodesk.Revit.DB.ExtensibleStorage;

namespace Aerodynamics.Revit.Storage;

/// <summary>Схема хранилища ручного ввода: имя системы и ввод системы в JSON (формат <see cref="Core.Storage.InputSetJson"/>).</summary>
internal static class InputStorageConfiguration
{
    public const string SystemName = "SystemName";
    public const string Json = "Json";

    public static readonly Guid Identity = new("5B1E7C2A-9D44-4F0B-8E63-2A7F1C0D9B41");

    /// <summary>Схема сессии; строится при первом обращении.</summary>
    public static Schema Create()
    {
        var schema = Schema.Lookup(Identity);
        if (schema is not null)
            return schema;
        var builder = new SchemaBuilder(Identity);
        builder.SetSchemaName("ToadTools_AerodynamicsInputs");
        builder.SetDocumentation("Ручной ввод КМС, потерь и источников плагина «Аэродинамика» ToadTools, по системе");
        builder.SetReadAccessLevel(AccessLevel.Public);
        builder.SetWriteAccessLevel(AccessLevel.Public);
        builder.AddSimpleField(SystemName, typeof(string));
        builder.AddSimpleField(Json, typeof(string));
        return builder.Finish();
    }
}
