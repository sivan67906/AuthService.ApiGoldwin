namespace AuthService.Application.Features.UserRoleMapping.CreateUserRoleMapping;

using AuthService.Application.Common.Interfaces;
using AuthService.Domain.Interfaces;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

public sealed record CreateUserRoleMappingCommand : IRequest<UserRoleMappingDto>
{
    public Guid UserId { get; init; }
    public Guid RoleId { get; init; }
    public Guid? DepartmentId { get; init; }
    public string AssignedByEmail { get; init; } = string.Empty;
}

public sealed class CreateUserRoleMappingCommandHandler : IRequestHandler<CreateUserRoleMappingCommand, UserRoleMappingDto>
{
    private readonly ICommandDbContext _commandContext;
    private readonly IQueryDbContext _queryContext;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly RoleManager<ApplicationRole> _roleManager;

    public CreateUserRoleMappingCommandHandler(
        ICommandDbContext commandContext,
        IQueryDbContext queryContext,
        UserManager<ApplicationUser> userManager,
        RoleManager<ApplicationRole> roleManager)
    {
        _commandContext = commandContext;
        _queryContext = queryContext;
        _userManager = userManager;
        _roleManager = roleManager;
    }

    public async Task<UserRoleMappingDto> Handle(CreateUserRoleMappingCommand request, CancellationToken cancellationToken)
    {
        // Validate user exists in Command DB
        var user = await _commandContext.Users
            .FirstOrDefaultAsync(u => u.Id == request.UserId, cancellationToken);
        if (user == null)
            throw new InvalidOperationException("User not found");

        // Validate role exists in Command DB
        var role = await _commandContext.Roles
            .Include(r => r.Department)
            .FirstOrDefaultAsync(r => r.Id == request.RoleId, cancellationToken);
        if (role == null)
            throw new InvalidOperationException("Role not found");

        // Validate department if provided
        Domain.Entities.Department? department = null;
        if (request.DepartmentId.HasValue)
        {
            department = await _commandContext.Departments
                .FirstOrDefaultAsync(d => d.Id == request.DepartmentId.Value, cancellationToken);
            if (department == null)
                throw new InvalidOperationException("Department not found");
        }

        // Check if mapping already exists in Command DB
        var existingMapping = await _commandContext.UserRoleMappings
            .FirstOrDefaultAsync(urm => urm.UserId == request.UserId &&
                                       urm.RoleId == request.RoleId &&
                                       urm.DepartmentId == request.DepartmentId, cancellationToken);
        if (existingMapping != null)
            throw new InvalidOperationException("User role mapping already exists");

        // Create the entity
        var entity = new Domain.Entities.UserRoleMapping
        {
            Id = Guid.NewGuid(),
            UserId = request.UserId,
            RoleId = request.RoleId,
            DepartmentId = request.DepartmentId,
            AssignedByEmail = request.AssignedByEmail,
            AssignedAt = DateTime.UtcNow,
            CreatedAt = DateTime.UtcNow
        };

        // Save to Command DB (SQL Server)
        _commandContext.UserRoleMappings.Add(entity);
        await _commandContext.SaveChangesAsync(cancellationToken);

        // IMPORTANT: Also add the role to ASP.NET Identity UserRoles table
        // This is required for authentication and authorization to work properly
        var identityResult = await _userManager.AddToRoleAsync(user, role.Name!);
        if (!identityResult.Succeeded)
        {
            // If role assignment fails, check if user already has the role
            var userRoles = await _userManager.GetRolesAsync(user);
            if (!userRoles.Contains(role.Name!))
            {
                throw new InvalidOperationException($"Failed to assign role to user: {string.Join(", ", identityResult.Errors.Select(e => e.Description))}");
            }
        }

        // Sync to Query DB (PostgreSQL) for immediate read consistency
        // 1. Sync UserRoleMapping table
        var queryEntity = new Domain.Entities.UserRoleMapping
        {
            Id = entity.Id,
            UserId = entity.UserId,
            RoleId = entity.RoleId,
            DepartmentId = entity.DepartmentId,
            AssignedByEmail = entity.AssignedByEmail,
            AssignedAt = entity.AssignedAt,
            IsActive = entity.IsActive,
            CreatedAt = entity.CreatedAt
        };

        _queryContext.UserRoleMappings.Add(queryEntity);

        // 2. CRITICAL: Also sync ASP.NET Identity UserRoles table to Query DB
        // Check if UserRole already exists in Query DB
        var existingUserRole = await _queryContext.UserRoles
            .FirstOrDefaultAsync(ur => ur.UserId == entity.UserId && ur.RoleId == entity.RoleId, cancellationToken);

        if (existingUserRole == null)
        {
            // Add to Query DB UserRoles table
            var queryUserRole = new Microsoft.AspNetCore.Identity.IdentityUserRole<Guid>
            {
                UserId = entity.UserId,
                RoleId = entity.RoleId
            };
            _queryContext.UserRoles.Add(queryUserRole);
        }

        try
        {
            await _queryContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // Ignore duplicate key exceptions - data already exists
            // This can happen if there's a race condition or the sync already occurred
        }

        return new UserRoleMappingDto
        {
            Id = entity.Id,
            UserId = entity.UserId,
            UserEmail = user.Email ?? string.Empty,
            UserName = user.UserName ?? string.Empty,
            RoleId = entity.RoleId,
            RoleName = role.Name ?? string.Empty,
            DepartmentId = entity.DepartmentId,
            DepartmentName = department?.Name ?? role.Department?.Name,
            AssignedByEmail = entity.AssignedByEmail,
            AssignedAt = entity.AssignedAt,
            IsActive = entity.IsActive,
            CreatedAt = entity.CreatedAt,
            UpdatedAt = entity.UpdatedAt
        };
    }
}