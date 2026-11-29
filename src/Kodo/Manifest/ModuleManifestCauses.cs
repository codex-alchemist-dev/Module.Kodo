namespace Cdax.Kodo.Manifest;

/// <summary>Stable cause codes for a rejected manifest (doc 46 section 11.2). They are matched by tests, journals and the install report.</summary>
public static class ModuleManifestCauses
{
    /// <summary>The manifest is over the size limit.</summary>
    public const string TooLarge = "manifest_too_large";

    /// <summary>The manifest nests too deeply.</summary>
    public const string TooDeep = "manifest_too_deep";

    /// <summary>A field appears more than once.</summary>
    public const string DuplicateField = "manifest_duplicate_field";

    /// <summary>Not JSON, not an object, a wrong value type, or an unknown field.</summary>
    public const string Malformed = "manifest_malformed";

    /// <summary>The module id is missing or invalid.</summary>
    public const string IdInvalid = "id_invalid";

    /// <summary>The name is missing, too long, or has control characters.</summary>
    public const string NameInvalid = "name_invalid";

    /// <summary>The kind is not first-party or third-party.</summary>
    public const string KindInvalid = "kind_invalid";

    /// <summary>The version is missing, too long, or not SemVer.</summary>
    public const string VersionInvalid = "version_invalid";

    /// <summary>The health contract version is not supported.</summary>
    public const string ContractUnsupported = "contract_unsupported";

    /// <summary>A dependency id is invalid, or names the module itself.</summary>
    public const string DependencyInvalid = "dependency_invalid";

    /// <summary>A dependency is listed twice.</summary>
    public const string DependencyDuplicate = "dependency_duplicate";

    /// <summary>A module is both a hard and a soft dependency.</summary>
    public const string DependencyConflict = "dependency_conflict";

    /// <summary>The health block is missing.</summary>
    public const string HealthMissing = "health_missing";

    /// <summary>A health field is missing or invalid.</summary>
    public const string HealthInvalid = "health_invalid";

    /// <summary>A probe id is invalid.</summary>
    public const string ProbeInvalid = "probe_invalid";

    /// <summary>A probe is listed twice.</summary>
    public const string ProbeDuplicate = "probe_duplicate";

    /// <summary>A probe is not in the probe catalogue.</summary>
    public const string ProbeUnknown = "probe_unknown";

    /// <summary>A runbook path is not a confined runbooks/*.json path.</summary>
    public const string RunbookPathInvalid = "runbook_path_invalid";

    /// <summary>A runbook path is listed twice.</summary>
    public const string RunbookDuplicate = "runbook_duplicate";

    /// <summary>A permission string is invalid.</summary>
    public const string PermissionInvalid = "permission_invalid";

    /// <summary>A permission is listed twice.</summary>
    public const string PermissionDuplicate = "permission_duplicate";

    /// <summary>A list has more entries than allowed.</summary>
    public const string TooManyEntries = "too_many_entries";

    /// <summary>The signature is missing.</summary>
    public const string SignatureMissing = "signature_missing";

    /// <summary>The signing key is unknown.</summary>
    public const string SignatureUnknownKey = "signature_unknown_key";

    /// <summary>The signing key is outside its validity period.</summary>
    public const string SignatureKeyOutsideValidity = "signature_key_outside_validity";

    /// <summary>The signature algorithm does not match the key.</summary>
    public const string SignatureAlgMismatch = "signature_alg_mismatch";

    /// <summary>The signature algorithm is not supported.</summary>
    public const string SignatureUnsupportedAlgorithm = "signature_unsupported_algorithm";

    /// <summary>The signature does not verify.</summary>
    public const string SignatureInvalid = "signature_invalid";
}
