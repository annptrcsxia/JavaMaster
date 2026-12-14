using JavaMaster.Api.Data;
using JavaMaster.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace JavaMaster.Api.Controllers;

[ApiController]
[Route("api/notifications")]
public class NotificationsController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly ICurrentUserService _me;

    public NotificationsController(AppDbContext db, ICurrentUserService me)
    {
        _db = db;
        _me = me;
    }

    [HttpGet]
    public async Task<IActionResult> GetAll()
    {
        var user = await _me.GetAsync();
        var notifications = await _db.Notifications
            .AsNoTracking()
            .Where(n => n.UserId == user.Id)
            .OrderByDescending(n => n.CreatedAt)
            .Take(50)
            .Select(n => new
            {
                n.Id,
                n.Message,
                n.Icon,
                n.Type,
                n.IsRead,
                n.CreatedAt
            })
            .ToListAsync();

        // The badge must reflect every unread row, not just the ones on this
        // page; otherwise older unread notifications stop being counted once
        // the list is longer than 50.
        var unread = await _db.Notifications
            .AsNoTracking()
            .CountAsync(n => n.UserId == user.Id && !n.IsRead);

        return Ok(new
        {
            unread,
            notifications
        });
    }

    [HttpPost("read")]
    public async Task<IActionResult> MarkAllRead()
    {
        var user = await _me.GetAsync();
        var unread = await _db.Notifications
            .Where(n => n.UserId == user.Id && !n.IsRead)
            .ToListAsync();

        foreach (var notification in unread)
            notification.IsRead = true;

        await _db.SaveChangesAsync();
        return Ok(new { unread = 0 });
    }

    // One notification at a time, for the per-item controls in the list.
    [HttpPost("{id:int}/read")]
    public Task<IActionResult> MarkRead(int id) => SetReadAsync(id, true);

    [HttpPost("{id:int}/unread")]
    public Task<IActionResult> MarkUnread(int id) => SetReadAsync(id, false);

    private async Task<IActionResult> SetReadAsync(int id, bool read)
    {
        var user = await _me.GetAsync();
        var notification = await _db.Notifications
            .FirstOrDefaultAsync(n => n.Id == id && n.UserId == user.Id);

        if (notification == null)
            return NotFound(new { error = "Notification not found." });

        if (notification.IsRead != read)
        {
            notification.IsRead = read;
            await _db.SaveChangesAsync();
        }

        return Ok(new
        {
            id = notification.Id,
            isRead = notification.IsRead,
            unread = await UnreadCountAsync(user.Id)
        });
    }

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> DeleteOne(int id)
    {
        var user = await _me.GetAsync();
        var notification = await _db.Notifications
            .FirstOrDefaultAsync(n => n.Id == id && n.UserId == user.Id);

        if (notification == null)
            return NotFound(new { error = "Notification not found." });

        _db.Notifications.Remove(notification);
        await _db.SaveChangesAsync();

        return Ok(new { deleted = id, unread = await UnreadCountAsync(user.Id) });
    }

    private Task<int> UnreadCountAsync(int userId) =>
        _db.Notifications.CountAsync(n => n.UserId == userId && !n.IsRead);

    [HttpDelete]
    public async Task<IActionResult> ClearAll()
    {
        var user = await _me.GetAsync();
        var notifications = await _db.Notifications
            .Where(n => n.UserId == user.Id)
            .ToListAsync();

        _db.Notifications.RemoveRange(notifications);
        await _db.SaveChangesAsync();
        return NoContent();
    }
}
