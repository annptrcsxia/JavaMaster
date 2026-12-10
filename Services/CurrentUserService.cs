using System.Security.Claims;
using JavaMaster.Api.Data;
using JavaMaster.Api.Entities;
using Microsoft.EntityFrameworkCore;

namespace JavaMaster.Api.Services;

public interface ICurrentUserService
{
    Task<User> GetAsync();
}

// The user comes from the login cookie. No cookie (or a deleted user) means 401.
public class CurrentUserService : ICurrentUserService
{
    private readonly AppDbContext _db;
    private readonly IHttpContextAccessor _http;

    public CurrentUserService(AppDbContext db, IHttpContextAccessor http)
    {
        _db = db;
        _http = http;
    }

    public async Task<User> GetAsync()
    {
        var idText = _http.HttpContext?.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!int.TryParse(idText, out var id))
            throw new UnauthorizedAccessException();

        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == id && !u.IsDeleted);
        return user ?? throw new UnauthorizedAccessException();
    }
}