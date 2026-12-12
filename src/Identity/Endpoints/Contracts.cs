using System.ComponentModel.DataAnnotations;
using RailBook.Identity.Data;

namespace RailBook.Identity.Endpoints;

public sealed class RegisterRequest
{
    [Required(ErrorMessage = "Enter your full name.")]
    [StringLength(100, MinimumLength = 2, ErrorMessage = "Name must be 2 to 100 characters.")]
    public string FullName { get; init; } = "";

    [Required(ErrorMessage = "Enter your email address.")]
    [EmailAddress(ErrorMessage = "Enter a valid email address.")]
    [StringLength(254, ErrorMessage = "Email is too long.")]
    public string Email { get; init; } = "";

    [Required(ErrorMessage = "Enter your mobile number."), RegularExpression("^[6-9][0-9]{9}$", ErrorMessage = "Enter a valid 10-digit Indian mobile number.")]
    public string Mobile { get; init; } = "";

    [Required(ErrorMessage = "Choose a password.")]
    [StringLength(128, MinimumLength = 8, ErrorMessage = "Password must be at least 8 characters.")]
    [RegularExpression("^(?=.*[A-Za-z])(?=.*[0-9]).+$", ErrorMessage = "Password must contain at least one letter and one number.")]
    public string Password { get; init; } = "";
}

public sealed class LoginRequest
{
    [Required(ErrorMessage = "Enter your email address.")]
    [EmailAddress(ErrorMessage = "Enter a valid email address.")]
    [StringLength(254)]
    public string Email { get; init; } = "";

    [Required(ErrorMessage = "Enter your password."), StringLength(128)]
    public string Password { get; init; } = "";
}

public sealed record UserResponse(Guid Id, string FullName, string Email, string Mobile, string Role)
{
    public static UserResponse From(User user) => new(user.Id, user.FullName, user.Email, user.Mobile, user.Role);
}

public sealed record AuthResponse(string AccessToken, DateTimeOffset ExpiresAt, UserResponse User);
