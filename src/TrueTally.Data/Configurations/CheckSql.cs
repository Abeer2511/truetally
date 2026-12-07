using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace TrueTally.Data.Configurations;

internal static class CheckSql
{
    public static string InList(string column, IEnumerable<string> values)
    {
        var quoted = string.Join(", ", values.Select(static v => $"'{v}'"));
        return $"[{column}] IN ({quoted})";
    }

    public static string NullableInList(string column, IEnumerable<string> values) =>
        $"[{column}] IS NULL OR {InList(column, values)}";

    public static void ConfigureCreatedAt<TEntity>(
        EntityTypeBuilder<TEntity> builder,
        Expression<Func<TEntity, DateTimeOffset>> createdAt)
        where TEntity : class
    {
        builder.Property(createdAt)
            .HasColumnName("created_at")
            .HasColumnType("datetimeoffset(3)")
            .HasDefaultValueSql("sysutcdatetime()")
            .IsRequired();
    }

    public static void ConfigureTimestamps<TEntity>(
        EntityTypeBuilder<TEntity> builder,
        Expression<Func<TEntity, DateTimeOffset>> createdAt,
        Expression<Func<TEntity, DateTimeOffset>> updatedAt)
        where TEntity : class
    {
        ConfigureCreatedAt(builder, createdAt);
        builder.Property(updatedAt)
            .HasColumnName("updated_at")
            .HasColumnType("datetimeoffset(3)")
            .HasDefaultValueSql("sysutcdatetime()")
            .IsRequired();
    }
}
