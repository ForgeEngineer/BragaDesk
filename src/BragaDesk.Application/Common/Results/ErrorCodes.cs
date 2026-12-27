namespace BragaDesk.Application.Common.Results;

/// <summary>
/// Stable error codes shared by every feature. Clients may switch on them, so they never change once shipped.
/// Auth codes use a "feature.reason" form (see <c>AuthErrors</c>); the CRM codes below are plain.
/// </summary>
public static class ErrorCodes
{
    public const string NotFound = "not_found";
    public const string Validation = "validation_failed";
    public const string AccountReadOnly = "account.read_only";

    /// <summary>409: the record still has live dependents (people, open deals); the counts are in the response.</summary>
    public const string HasDependents = "has_dependents";

    /// <summary>409: an outbound activity to a person or company that is (effectively) Do Not Contact.</summary>
    public const string DoNotContact = "do_not_contact";

    /// <summary>422: a person linked to a company takes the company's status; their own cannot be changed.</summary>
    public const string StatusFromCompany = "status_from_company";

    /// <summary>422: whoever is in charge of a company is in charge of its people.</summary>
    public const string InChargeFromCompany = "in_charge_from_company";

    /// <summary>409: the deal is Won or Lost; reopen it first.</summary>
    public const string DealClosed = "deal_closed";

    /// <summary>409: only a Won or Lost deal can be reopened.</summary>
    public const string DealNotClosed = "deal_not_closed";

    /// <summary>409: the task is done; reopen it first.</summary>
    public const string TaskCompleted = "task_completed";

    /// <summary>422: the primary contact must be a person of that company.</summary>
    public const string PersonNotInCompany = "person_not_in_company";

    /// <summary>409: the file to import is not the one that was previewed.</summary>
    public const string FileChanged = "file_changed";

    /// <summary>409: the starter templates are only for an account that has none.</summary>
    public const string TemplatesExist = "templates_exist";

    /// <summary>409: the template is "Use exactly as written", so there is no AI draft from it.</summary>
    public const string TemplateAsWritten = "template_as_written";

    /// <summary>403: only a manager (role Owner) may do this.</summary>
    public const string OwnerOnly = "owner_only";

    /// <summary>403: a member deletes only what they wrote themselves; a manager may delete it.</summary>
    public const string NotYours = "not_yours";

    /// <summary>409: the account has as many people as it can, open invites included.</summary>
    public const string TeamFull = "team_full";

    /// <summary>409: this person is on the team already (or was removed, and can be brought back).</summary>
    public const string AlreadyOnTeam = "already_on_team";

    /// <summary>409: there is an open invite for this email.</summary>
    public const string AlreadyInvited = "already_invited";

    /// <summary>409: the account would be left without a manager.</summary>
    public const string LastManager = "last_manager";

    /// <summary>409: nobody removes themselves.</summary>
    public const string NotYourself = "not_yourself";

    /// <summary>409: a reset link is for a member, never for another manager.</summary>
    public const string MembersOnly = "members_only";
}
