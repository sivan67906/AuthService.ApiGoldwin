using System.IO;
using System.Net;
using AuthService.Application.Common.Interfaces;
using AuthService.Domain.Constants;
using AuthService.Domain.Interfaces;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace AuthService.Application.Features.Auth.Register;

public class RegisterCommandHandler : IRequestHandler<RegisterCommand, RegisterResultDto>
{
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IQueryDbContext _queryContext;
    private readonly IEmailService _emailService;
    private readonly IConfiguration _configuration;
    private readonly ILogger<RegisterCommandHandler> _logger;

    public RegisterCommandHandler(
        UserManager<ApplicationUser> userManager,
        IQueryDbContext queryContext,
        IEmailService emailService,
        IConfiguration configuration,
        ILogger<RegisterCommandHandler> logger)
    {
        _userManager = userManager;
        _queryContext = queryContext;
        _emailService = emailService;
        _configuration = configuration;
        _logger = logger;
    }

    public async Task<RegisterResultDto> Handle(RegisterCommand request, CancellationToken cancellationToken)
    {
        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            Email = request.Email,
            UserName = request.Email,
            FirstName = request.FirstName,
            LastName = request.LastName,
            EmailConfirmed = false
        };

        // Save to Command DB (SQL Server) via UserManager
        var result = await _userManager.CreateAsync(user, request.Password);
        if (!result.Succeeded)
        {
            var errors = string.Join(";", result.Errors);
            throw new InvalidOperationException($"Unable to register user: {errors}");
        }

        // IMPORTANT: Sync user to Query DB (PostgreSQL) for immediate read consistency
        try
        {
            var queryUser = new ApplicationUser
            {
                Id = user.Id,
                UserName = user.UserName,
                NormalizedUserName = user.NormalizedUserName,
                Email = user.Email,
                NormalizedEmail = user.NormalizedEmail,
                EmailConfirmed = user.EmailConfirmed,
                PasswordHash = user.PasswordHash,
                SecurityStamp = user.SecurityStamp,
                ConcurrencyStamp = user.ConcurrencyStamp,
                PhoneNumber = user.PhoneNumber,
                PhoneNumberConfirmed = user.PhoneNumberConfirmed,
                TwoFactorEnabled = user.TwoFactorEnabled,
                LockoutEnd = user.LockoutEnd,
                LockoutEnabled = user.LockoutEnabled,
                AccessFailedCount = user.AccessFailedCount,
                FirstName = user.FirstName,
                LastName = user.LastName,
                IsActive = user.IsActive
            };

            _queryContext.ApplicationUsers.Add(queryUser);
            await _queryContext.SaveChangesAsync(cancellationToken);

            _logger.LogInformation("User {UserId} synced to Query DB successfully", user.Id);
        }
        catch (DbUpdateException ex)
        {
            // Log but don't fail - data already exists or will sync later
            _logger.LogWarning(ex, "Failed to sync user {UserId} to Query DB - may already exist", user.Id);
        }

        // Assign PendingUser role by default
        //await _userManager.AddToRoleAsync(user, Roles.PendingUser);

        // Send confirmation email automatically
        await SendConfirmationEmailAsync(user, cancellationToken);

        return new RegisterResultDto
        {
            UserId = user.Id.ToString(),
            Email = user.Email!
        };
    }

    private async Task SendConfirmationEmailAsync(ApplicationUser user, CancellationToken cancellationToken)
    {
        try
        {
            // Generate email confirmation token
            var token = await _userManager.GenerateEmailConfirmationTokenAsync(user);
            var encodedToken = WebUtility.UrlEncode(token);

            // Get callback URL from configuration
            var callbackBaseUrl = _configuration["Email:ConfirmationCallbackUrl"]
                ?? "https://localhost:22500/confirm-email";

            var callbackUrl = $"{callbackBaseUrl}?email={WebUtility.UrlEncode(user.Email)}&token={encodedToken}";

            // Prepare user's full name
            var fullName = $"{user.FirstName} {user.LastName}".Trim();
            if (string.IsNullOrWhiteSpace(fullName))
            {
                fullName = user.Email ?? "User";
            }

            // Load email template
            var baseDir = AppContext.BaseDirectory;
            var templatePath = Path.Combine(baseDir, "EmailTemplates", "confirmmail-verify-email.html");

            if (!File.Exists(templatePath))
            {
                _logger.LogWarning("Email template not found at {TemplatePath}. Email not sent.", templatePath);
                return;
            }

            var html = await File.ReadAllTextAsync(templatePath, cancellationToken);

            // Replace placeholders in template
            html = html.Replace("https://pixinvent.com?verification_url", callbackUrl);
            html = html.Replace("John Doe", fullName);

            // Extract domain from user email for support email
            var emailDomain = user.Email?.Split('@').LastOrDefault() ?? "example.com";
            html = html.Replace("support@example.com", $"support@{emailDomain}");

            // Send the email
            await _emailService.SendAsync(
                user.Email!,
                "Confirm your email",
                html,
                cancellationToken);

            _logger.LogInformation(
                "Confirmation email sent successfully to {Email} for user {UserId}",
                user.Email,
                user.Id);
        }
        catch (Exception ex)
        {
            // Log the error but don't fail the registration
            // User can request a new confirmation email later
            _logger.LogError(
                ex,
                "Failed to send confirmation email to {Email} for user {UserId}. User can request a new confirmation email.",
                user.Email,
                user.Id);
        }
    }
}