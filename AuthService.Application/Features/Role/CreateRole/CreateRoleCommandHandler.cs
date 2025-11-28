using AuthService.Application.Common.Interfaces;
using AuthService.Domain.Interfaces;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AuthService.Application.Features.Role.CreateRole;

public sealed class CreateRoleCommandHandler : IRequestHandler<CreateRoleCommand, RoleDto>
{
    private readonly RoleManager<ApplicationRole> _roleManager;
    private readonly IQueryDbContext _queryContext;
    private readonly ILogger<CreateRoleCommandHandler> _logger;

    public CreateRoleCommandHandler(
        RoleManager<ApplicationRole> roleManager,
        IQueryDbContext queryContext,
        ILogger<CreateRoleCommandHandler> logger)
    {
        _roleManager = roleManager;
        _queryContext = queryContext;
        _logger = logger;
    }

    public async Task<RoleDto> Handle(CreateRoleCommand request, CancellationToken cancellationToken)
    {
        // Check if role already exists
        var existingRole = await _roleManager.FindByNameAsync(request.Name);
        if (existingRole != null)
        {
            throw new InvalidOperationException($"Role with name '{request.Name}' already exists");
        }

        // Validate department if provided
        if (request.DepartmentId.HasValue)
        {
            var departmentExists = await _queryContext.Departments
                .AnyAsync(d => d.Id == request.DepartmentId.Value && !d.IsDeleted, cancellationToken);

            if (!departmentExists)
            {
                throw new InvalidOperationException($"Department with ID '{request.DepartmentId.Value}' not found");
            }
        }

        var role = new ApplicationRole
        {
            Name = request.Name,
            Description = request.Description,
            DepartmentId = request.DepartmentId
        };

        // Create in Command DB (SQL Server) via RoleManager
        var result = await _roleManager.CreateAsync(role);

        if (!result.Succeeded)
        {
            throw new InvalidOperationException($"Failed to create role: {string.Join(", ", result.Errors.Select(e => e.Description))}");
        }

        // CRITICAL FIX: Sync role to Query DB (PostgreSQL) for immediate read consistency
        try
        {
            var queryRole = new ApplicationRole
            {
                Id = role.Id,
                Name = role.Name,
                NormalizedName = role.NormalizedName,
                Description = role.Description,
                DepartmentId = role.DepartmentId,
                ConcurrencyStamp = role.ConcurrencyStamp
            };

            _queryContext.ApplicationRoles.Add(queryRole);
            await _queryContext.SaveChangesAsync(cancellationToken);

            _logger.LogInformation("Role {RoleId} ({RoleName}) synced to Query DB successfully", role.Id, role.Name);
        }
        catch (DbUpdateException ex)
        {
            // Log but don't fail - data already exists or will sync later
            _logger.LogWarning(ex, "Failed to sync role {RoleId} ({RoleName}) to Query DB - may already exist", role.Id, role.Name);
        }

        string? departmentName = null;
        if (request.DepartmentId.HasValue)
        {
            var department = await _queryContext.Departments
                .FirstOrDefaultAsync(d => d.Id == request.DepartmentId.Value, cancellationToken);
            departmentName = department?.Name;
        }

        return new RoleDto(role.Id, role.Name!, role.Description, role.DepartmentId, departmentName);
    }
}