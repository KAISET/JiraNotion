using System.Text.Json;

namespace JiraANotion;

/// <summary>Reads values that may be missing or null without throwing.</summary>
public static class JsonReading
{
    public static string? OptionalString(JsonElement parent, string propertyName)
    {
        bool propertyHasText = parent.TryGetProperty(propertyName, out JsonElement value) && value.ValueKind == JsonValueKind.String;
        return propertyHasText ? value.GetString() : null;
    }

    public static string? OptionalNestedString(JsonElement parent, string objectName, string propertyName)
    {
        bool nestedObjectExists = parent.TryGetProperty(objectName, out JsonElement nestedObject) && nestedObject.ValueKind == JsonValueKind.Object;
        return nestedObjectExists ? OptionalString(nestedObject, propertyName) : null;
    }
}
