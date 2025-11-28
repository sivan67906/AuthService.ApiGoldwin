using AuthService.Domain.Interfaces;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace AuthService.Application.Features.UserRoleMapping.GetUsersWithoutRoles;

public sealed class GetUsersWithoutRolesQueryHandler : IRequestHandler<GetUsersWithoutRolesQuery, List<UserWithoutRoleDto>>
{
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IQueryDbContext _queryContext;

    public GetUsersWithoutRolesQueryHandler(
        UserManager<ApplicationUser> userManager,
        IQueryDbContext queryContext)
    {
        _userManager = userManager;
        _queryContext = queryContext;
    }

    public async Task<List<UserWithoutRoleDto>> Handle(GetUsersWithoutRolesQuery request, CancellationToken cancellationToken)
    {
        // Get all user IDs that have role mappings
        var userIdsWithRoles = await _queryContext.UserRoleMappings
            .AsNoTracking()
            .Where(urm => urm.IsActive)
            .Select(urm => urm.UserId)
            .Distinct()
            .ToListAsync(cancellationToken);

        // Get active users without role mappings
        var usersWithoutRoles = await _userManager.Users
            .AsNoTracking()
            .Where(u => u.IsActive && !userIdsWithRoles.Contains(u.Id))
            .OrderBy(u => u.Email)
            .ToListAsync(cancellationToken);

        return usersWithoutRoles.Select(u => new UserWithoutRoleDto
        {
            Id = u.Id,
            Email = u.Email ?? string.Empty,
            UserName = u.UserName,
            FirstName = u.FirstName,
            LastName = u.LastName,
            IsActive = u.IsActive
        }).ToList();
    }
}