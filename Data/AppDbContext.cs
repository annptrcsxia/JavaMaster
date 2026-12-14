using JavaMaster.Api.Entities;
using JavaMaster.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace JavaMaster.Api.Data;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    public DbSet<User> Users => Set<User>();
    public DbSet<Topic> Topics => Set<Topic>();
    public DbSet<Question> Questions => Set<Question>();
    public DbSet<LearnSection> LearnSections => Set<LearnSection>();
    public DbSet<LearnNode> LearnNodes => Set<LearnNode>();
    public DbSet<NodeQuestion> NodeQuestions => Set<NodeQuestion>();
    public DbSet<UserNodeProgress> UserNodeProgress => Set<UserNodeProgress>();
    public DbSet<Rank> Ranks => Set<Rank>();
    public DbSet<QuestionAttempt> QuestionAttempts => Set<QuestionAttempt>();
    public DbSet<ShopItem> ShopItems => Set<ShopItem>();
    public DbSet<UserInventory> UserInventory => Set<UserInventory>();
    public DbSet<Purchase> Purchases => Set<Purchase>();
    public DbSet<UserDailyChallenge> UserDailyChallenges => Set<UserDailyChallenge>();
    public DbSet<UserBadge> UserBadges => Set<UserBadge>();
    public DbSet<Deck> Decks => Set<Deck>();
    public DbSet<UserDeckProgress> UserDeckProgress => Set<UserDeckProgress>();
    public DbSet<DeckStudySession> DeckStudySessions => Set<DeckStudySession>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<ErrorRule> ErrorRules => Set<ErrorRule>();
    public DbSet<Quiz> Quizzes => Set<Quiz>();
    public DbSet<QuizItem> QuizItems => Set<QuizItem>();
    public DbSet<QuizPlayer> QuizPlayers => Set<QuizPlayer>();
    public DbSet<QuizAnswer> QuizAnswers => Set<QuizAnswer>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<User>(e =>
        {
            e.HasIndex(u => u.MicrosoftObjectId).IsUnique();
            e.HasIndex(u => u.Email).IsUnique();
            e.Property(u => u.Role).HasConversion<string>().HasMaxLength(20);
            e.Property(u => u.Email).HasMaxLength(200);
            e.Property(u => u.MicrosoftObjectId).HasMaxLength(100);
            e.Property(u => u.Username).HasMaxLength(30);
            e.Property(u => u.PasswordHash).HasMaxLength(500);
            e.Property(u => u.SecurityStamp).HasMaxLength(64);
            // Existing rows and the old shared test player have no username, so
            // the unique index only covers real accounts.
            e.HasIndex(u => u.Username).IsUnique().HasFilter("[Username] IS NOT NULL");
            e.Property(u => u.School).HasMaxLength(100);
            e.Property(u => u.Grade).HasMaxLength(50);
            e.Property(u => u.AvatarPath).HasMaxLength(100);
        });

        b.Entity<Question>(e =>
        {
            e.Property(q => q.Type).HasConversion<string>().HasMaxLength(30);
            e.Property(q => q.Purpose).HasConversion<string>().HasMaxLength(20);
            // Content that comes from the code carries a key, so it can only be seeded once.
            e.HasIndex(q => q.Code).IsUnique().HasFilter("[Code] IS NOT NULL");
            // The daily challenge finds the active daily questions in one pass.
            e.HasIndex(q => new { q.Purpose, q.IsActive });
        });

        b.Entity<QuestionAttempt>(e =>
        {
            // Finishing a lesson asks for this player's correct answers in this
            // node since the last play. The included QuestionId keeps the query
            // covered by the index instead of looking the table up again.
            e.HasIndex(a => new { a.UserId, a.LearnNodeId, a.IsCorrect, a.CreatedAt })
                .IncludeProperties(a => a.QuestionId);
        });

        b.Entity<LearnNode>(e =>
        {
            e.Property(n => n.NodeType).HasConversion<string>().HasMaxLength(20);
        });

        // Composite keys: no separate Id column needed
        b.Entity<NodeQuestion>(e =>
        {
            e.HasKey(x => new { x.LearnNodeId, x.QuestionId });
        });

        b.Entity<UserBadge>(e =>
        {
            // One badge per lesson, so finishing a lesson again does not earn another.
            e.HasIndex(x => new { x.UserId, x.LearnNodeId }).IsUnique();
        });

        b.Entity<UserNodeProgress>(e =>
        {
            e.HasKey(x => new { x.UserId, x.LearnNodeId });
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        });
        b.Entity<ShopItem>(e =>
        {
            e.Property(s => s.Code).HasMaxLength(30);
            e.HasIndex(s => s.Code).IsUnique();
        });

        b.Entity<UserInventory>(e =>
        {
            e.HasKey(x => new { x.UserId, x.ShopItemId });
        });
        b.Entity<UserDailyChallenge>(e =>
        {
            e.HasKey(x => new { x.UserId, x.Date });   // one row per player per day
        });

        b.Entity<Purchase>(e =>
        {
            // Purchase history belongs to one player, so this keeps that read cheap.
            e.HasIndex(p => p.UserId);
        });

        b.Entity<Deck>(e =>
        {
            e.Property(d => d.Name).HasMaxLength(GameRules.DeckNameColumnMaxLength);
            e.Property(d => d.Description).HasMaxLength(GameRules.DeckDescriptionMaxLength);
            e.Property(d => d.Share).HasMaxLength(10);
            e.Property(d => d.ShareCode).HasMaxLength(GameRules.DeckShareCodeLength);
            e.Property(d => d.Cards).HasColumnType("nvarchar(max)");
            // OwnerUserId is the foreign key; without this EF would add a second,
            // shadow OwnerId column and point the FK at that instead.
            e.HasOne(d => d.Owner).WithMany().HasForeignKey(d => d.OwnerUserId);
            e.HasIndex(d => d.OwnerUserId);
            // Old rows start with "" until the migration fills them, so the unique
            // index skips the empty value.
            e.HasIndex(d => d.ShareCode).IsUnique().HasFilter("[ShareCode] <> ''");
        });

        b.Entity<UserDeckProgress>(e =>
        {
            e.HasKey(x => new { x.UserId, x.DeckId });
            // Deleting a deck removes its progress. The user link does not cascade,
            // because User -> Deck -> progress is already a cascade path.
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.NoAction);
            e.HasOne(x => x.Deck).WithMany().HasForeignKey(x => x.DeckId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.UserId, x.LastPlayedAt });
        });

        b.Entity<DeckStudySession>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.AnswersJson).HasColumnType("nvarchar(max)");
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.NoAction);
            e.HasOne(x => x.Deck).WithMany().HasForeignKey(x => x.DeckId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.UserId, x.DeckId, x.CompletedAt });
        });

        b.Entity<Notification>(e =>
        {
            e.Property(x => x.Message).HasMaxLength(500);
            e.Property(x => x.Icon).HasMaxLength(20);
            e.Property(x => x.Type).HasMaxLength(30);
            // The bell reads unread notifications for one player, newest first.
            e.HasIndex(x => new { x.UserId, x.IsRead, x.CreatedAt });
        });

        b.Entity<ErrorRule>(e =>
        {
            e.HasData(ErrorRuleSeed.All);   // the 15 friendly-error rows
        });

        b.Entity<Quiz>(e =>
        {
            e.Property(q => q.Name).HasMaxLength(GameRules.DeckNameColumnMaxLength);
            e.Property(q => q.Share).HasMaxLength(10);
            e.Property(q => q.Status).HasMaxLength(10);
            e.Property(q => q.Code).HasMaxLength(6);
            // OwnerUserId is the foreign key, same as Deck. Without this EF adds
            // a second, shadow OwnerId column and points the FK at it.
            e.HasOne(q => q.Owner).WithMany().HasForeignKey(q => q.OwnerUserId);
            e.HasIndex(q => q.OwnerUserId);
            e.HasIndex(q => q.Code).IsUnique();
        });

        b.Entity<QuizItem>(e =>
        {
            e.Property(i => i.Type).HasMaxLength(30);
            e.Property(i => i.Question).HasMaxLength(GameRules.DeckQuestionMaxLength);
            e.HasIndex(i => new { i.QuizId, i.Position }).IsUnique();
        });

        b.Entity<QuizPlayer>(e =>
        {
            e.Property(p => p.Name).HasMaxLength(30);
            e.HasIndex(p => new { p.QuizId, p.Name }).IsUnique();
        });

        b.Entity<QuizAnswer>(e =>
        {
            // One answer per player per question, and a covered read for the
            // monitor's live tallies.
            e.HasIndex(a => new { a.PlayerId, a.ItemPosition }).IsUnique();
            e.HasIndex(a => new { a.QuizId, a.ItemPosition });
        });
    }
}