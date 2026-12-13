using System.ComponentModel.DataAnnotations;
using HelpDesk.API.Constants;

namespace HelpDesk.API.DTOs.Users;

/// <summary>
/// Validates that a role collection is non-empty, contains only supported application roles,
/// and has no duplicate role names (case-insensitive).
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter)]
public sealed class ValidRolesAttribute : ValidationAttribute
{
    private static readonly HashSet<string> AllowedRoles = new(StringComparer.OrdinalIgnoreCase)
    {
        AppRoles.Requester,
        AppRoles.Assignee,
        AppRoles.Admin
    };

    protected override ValidationResult? IsValid(object? value, ValidationContext validationContext)
    {
        if (value is not IEnumerable<string> roles)
        {
            return new ValidationResult("At least one role must be supplied.");
        }

        var roleList = roles.ToList();
        if (roleList.Count == 0)
        {
            return new ValidationResult("At least one role must be supplied.");
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var role in roleList)
        {
            if (string.IsNullOrWhiteSpace(role))
            {
                return new ValidationResult("Role names must not be empty.");
            }

            var trimmed = role.Trim();
            if (!AllowedRoles.Contains(trimmed))
            {
                return new ValidationResult(
                    $"Role '{trimmed}' is not supported. Allowed roles are: {AppRoles.Requester}, {AppRoles.Assignee}, {AppRoles.Admin}.");
            }

            if (!seen.Add(trimmed))
            {
                return new ValidationResult($"Duplicate role '{trimmed}' is not permitted.");
            }
        }

        return ValidationResult.Success;
    }
}
