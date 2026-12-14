using JavaMaster.Api.Entities;
using Microsoft.EntityFrameworkCore;
using JavaMaster.Api.Services;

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
    public DbSet<DeckCard> DeckCards => Set<DeckCard>();
    public DbSet<ErrorRule> ErrorRules => Set<ErrorRule>();
    public DbSet<PracticePass> PracticePasses => Set<PracticePass>();
    public DbSet<DeckPayout> DeckPayouts => Set<DeckPayout>();
    public DbSet<DeckAttempt> DeckAttempts => Set<DeckAttempt>();
    public DbSet<DeckRun> DeckRuns => Set<DeckRun>();
    public DbSet<DeckRunCard> DeckRunCards => Set<DeckRunCard>();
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

        b.Entity<Deck>(e =>
        {
            e.Property(d => d.Name).HasMaxLength(GameRules.DeckNameMaxLength);
            e.Property(d => d.Share).HasMaxLength(10);
            e.Property(d => d.ShareCode).HasMaxLength(GameRules.DeckShareCodeLength);
            e.HasIndex(d => d.OwnerUserId);
            e.HasIndex(d => d.ShareCode).IsUnique();
        });

        b.Entity<DeckCard>(e =>
        {
            e.Property(c => c.Type).HasMaxLength(30);
            e.Property(c => c.Question).HasMaxLength(GameRules.DeckQuestionMaxLength);
            e.HasIndex(c => new { c.DeckId, c.Position }).IsUnique();
        });

        b.Entity<ErrorRule>(e =>
        {
            e.HasData(ErrorRuleSeed.All);   // the 15 friendly-error rows
        });

        b.Entity<PracticePass>(e => e.HasKey(x => new { x.UserId, x.LearnNodeId, x.ItemId }));

        // One row per player, per deck, per day
        b.Entity<DeckPayout>(e => e.HasKey(x => new { x.UserId, x.DeckId, x.Date }));

        b.Entity<DeckAttempt>(e =>
        {
            e.HasIndex(a => new { a.DeckId, a.UserId });
        });

        b.Entity<DeckRun>(e => e.HasIndex(r => new { r.UserId, r.DeckId }));
        b.Entity<DeckRunCard>(e => e.HasKey(x => new { x.RunId, x.Position }));

        b.Entity<Quiz>(e =>
        {
            e.Property(q => q.Name).HasMaxLength(GameRules.DeckNameMaxLength);
            e.Property(q => q.Share).HasMaxLength(10);
            e.Property(q => q.Status).HasMaxLength(10);
            e.Property(q => q.Code).HasMaxLength(6);
            e.HasIndex(q => q.OwnerUserId);
            e.HasIndex(q => q.Code).IsUnique();
        });

        b.Entity<QuizAnswer>(e =>
        {
            e.HasIndex(a => new { a.PlayerId, a.ItemPosition }).IsUnique();
            e.HasIndex(a => new { a.QuizId, a.ItemPosition });
        });

        b.Entity<QuizPlayer>(e =>
        {
            e.Property(p => p.Name).HasMaxLength(30);
            e.HasIndex(p => new { p.QuizId, p.Name }).IsUnique();
        });

        b.Entity<QuizItem>(e =>
        {
            e.Property(i => i.Type).HasMaxLength(30);
            e.Property(i => i.Question).HasMaxLength(GameRules.DeckQuestionMaxLength);
            e.HasIndex(i => new { i.QuizId, i.Position }).IsUnique();
        });
    }
}