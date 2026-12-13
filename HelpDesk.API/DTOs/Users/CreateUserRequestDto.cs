using System.ComponentModel.DataAnnotations;

namespace HelpDesk.API.DTOs.Users;

/// <summary>
/// Request payload for creating a new employee account by an Admin.
/// </summary>
public sealed class CreateUserRequestDto : IValidatableObject
{
    [Required]
    [EmailAddress]
    [MaxLength(256)]
    public string Email { get; set; } = string.Empty;

    [Required]
    [MaxLength(100)]
    public string FirstName { get; set; } = string.Empty;

    [Required]
    [MaxLength(100)]
    public string LastName { get; set; } = string.Empty;

    [Required]
    [MinLength(8)]
    [MaxLength(128)]
    public string TemporaryPassword { get; set; } = string.Empty;

    [Required]
    [ValidRoles]
    public List<string> Roles { get; set; } = [];

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!string.IsNullOrEmpty(TemporaryPassword))
        {
            var hasUpper = TemporaryPassword.Any(char.IsUpper);
            var hasLower = TemporaryPassword.Any(char.IsLower);
            var hasDigit = TemporaryPassword.Any(char.IsDigit);
            var hasNonAlphanumeric = TemporaryPassword.Any(c => !char.IsLetterOrDigit(c));

            if (!hasUpper || !hasLower || !hasDigit || !hasNonAlphanumeric)
            {
                yield return new ValidationResult(
                    "TemporaryPassword must contain at least one uppercase letter, one lowercase letter, one digit, and one non-alphanumeric character.",
                    [nameof(TemporaryPassword)]);
            }
        }
    }
}
