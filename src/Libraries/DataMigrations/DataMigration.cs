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
    /// <summary>The table's primary key.</summary>
    Guid Id { get; }
}

/// <summary>
/// Represents a data migration for the given table name backed by a <typeparamref name="TEntity"/>.
/// </summary>
public abstract class DataMigration<TEntity> : DataMigration where TEntity : IDataMigrationEntity
{
    /// <summary>
    /// The properties the transform reads
    /// </summary>
    public abstract Expression<Func<TEntity, object?>> Inputs { get; }

    /// <summary>
    /// The properties the transform writes
    /// </summary>
    public abstract Expression<Func<TEntity, object?>> Outputs { get; }

    /// <summary>
    /// Invoked per-entity; gives the current data as an input, and returns the transformed output
    /// </summary>
    public abstract ValueTask<TEntity> TransformAsync(TEntity entity, CancellationToken cancellationToken);
}
