namespace CarTracker.Shared;

/// <summary>
/// Reads a <see cref="DocumentType"/> from the name a client sent, including the one retired name it still
/// accepts.
/// </summary>
/// <remarks>
/// <para>
/// <c>Photo</c> was renamed <see cref="DocumentType.ConditionPhoto"/> with the photo gallery. A client that still
/// sends <c>"Photo"</c> gets a condition photo rather than a 400. The alias is accepted on the way in only: the
/// contract and the generated client name <c>ConditionPhoto</c> alone, and responses never write <c>Photo</c>.
/// </para>
/// <para>
/// The upload form goes through <see cref="TryParse"/>; the document PATCH body goes through
/// <c>DocumentTypeAliasJsonConverter</c> on <c>DocumentPatch.Type</c>.
/// </para>
/// </remarks>
public static class DocumentTypeNames
{
    /// <summary>The retired name for <see cref="DocumentType.ConditionPhoto"/>.</summary>
    public const string RetiredPhoto = "Photo";

    /// <summary>The member a retired name stands for, or false when the name is not one.</summary>
    public static bool TryResolveAlias(string? name, out DocumentType type)
    {
        if (string.Equals(name?.Trim(), RetiredPhoto, StringComparison.OrdinalIgnoreCase))
        {
            type = DocumentType.ConditionPhoto;
            return true;
        }

        type = default;
        return false;
    }

    /// <summary>
    /// A member name, case-insensitively, or the retired <c>Photo</c>. Anything else is false and the caller
    /// refuses it.
    /// </summary>
    public static bool TryParse(string? name, out DocumentType type) =>
        TryResolveAlias(name, out type) || Enum.TryParse(name, ignoreCase: true, out type);
}
