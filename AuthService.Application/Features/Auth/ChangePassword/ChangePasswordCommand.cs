namespace AuthService.Application.Features.Auth.ChangePassword;

public record ChangePasswordCommand(
    string UserId,
    string CurrentPassword,
    string NewPassword,
    string? IpAddress = null) : IRequest<bool>;
