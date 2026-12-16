using System.Linq.Expressions;

namespace Bit.DataMigrations;

/// <summary>
/// A data migration, registered with <see cref="DataMigrationsServiceCollectionExtensions.AddDataMigration{T}"/>.
/// Derive from <see cref="DataMigration{TEntity}"/>.
/// </summary>
public abstract class DataMigration
{
    private protected DataMigration() { }

    /// <summary>A unique PascalCase name, shared by the migration's markers in every schema migration chain.</summary>
    public abstract string Name { get; }

    /// <summary>The table converted, named as it was at the migration's marker.</summary>
    public abstract string Table { get; }

    /// <summary>Rows read and written per batch.</summary>
    public virtual int BatchSize => 1000;

    public virtual int PartitionCount => 1;

    /// <summary>Partitions processed in parallel per run.</summary>
    public virtual int MaxParallelBatches => 1;

    public virtual TimeSpan LeaseDuration => TimeSpan.FromMinutes(10);
}

/// <summary>The columns a data migration reads, as properties named for the columns as they were at its marker.</summary>
public interface IDataMigrationEntity
{
    /// <summary>The table's primary key, always read, so it's neither an input nor an output.</summary>
    Guid Id { get; }
}

/// <summary>
/// A data migration of <see cref="DataMigration.Table"/>, whose rows are read as <typeparamref name="TEntity"/>. It runs
/// at its marker against the schema as it was there, so it never uses repositories or entity models. Each row's
/// <see cref="Outputs"/> are written with check-and-set: a row whose <see cref="Inputs"/> changed since it was read
/// keeps its values and counts as skipped.
/// </summary>
public abstract class DataMigration<TEntity> : DataMigration where TEntity : IDataMigrationEntity
{
    /// <summary>
    /// The properties the transform reads, like <c>t => t.Foo</c> or <c>t => new { t.Foo, t.Bar }</c>. While the
    /// migration runs, every writer must keep writing them.
    /// </summary>
    public abstract Expression<Func<TEntity, object?>> Inputs { get; }

    /// <summary>
    /// The properties the transform writes, selected like <see cref="Inputs"/>; every other property must be an input.
    /// An output that isn't an input, like a new column, is read only to skip rows already converted.
    /// </summary>
    public abstract Expression<Func<TEntity, object?>> Outputs { get; }

    /// <summary>
    /// Returns the row with its outputs converted, which isn't written if they're unchanged, so an already converted
    /// row converts to itself. Throw, or change anything but an output, to count the row as failed.
    /// </summary>
    public abstract ValueTask<TEntity> TransformAsync(TEntity entity, CancellationToken cancellationToken);
}
