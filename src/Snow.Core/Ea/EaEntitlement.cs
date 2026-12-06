namespace Snow.Core.Ea;

public sealed record EaEntitlement(
    string EntitlementId,
    string EntitlementTag,
    string GroupName,
    string ItemId,
    string EntitlementType,
    string EntitlementSource,
    string GrantDate,
    string LastModifiedDate,
    string TerminationDate,
    int UseCount,
    int Version);
