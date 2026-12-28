using System.Linq.Expressions;
using System.Reflection;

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

    /// <summary>Rows read and written per batch, at most 10,000.</summary>
    public virtual int BatchSize => 1000;

    /// <summary>
    /// Partitions the table is split into, at most 50. A table with fewer than two rows for each gets fewer.
    /// </summary>
    public virtual int PartitionCount => 1;

    /// <summary>Partitions processed in parallel per run, at most 8.</summary>
    public virtual int MaxParallelBatches => 1;

    /// <summary>
    /// How long a run holds a partition without renewing its lease, more than a minute.
    /// </summary>
    public virtual TimeSpan LeaseDuration => TimeSpan.FromMinutes(5);

    internal abstract Type EntityType { get; }

    internal abstract DataMigrationColumns Columns { get; }

    /// <summary>Returns the migration, or throws if its settings, inputs or outputs are invalid.</summary>
    internal DataMigration Validate()
    {
        Check(nameof(BatchSize), BatchSize, 10_000);
        Check(nameof(PartitionCount), PartitionCount, 50);
        Check(nameof(MaxParallelBatches), MaxParallelBatches, 8);
        if (LeaseDuration <= DataMigrationRunner.MaxPacing)
        {
            throw new InvalidOperationException(
                $"Data migration {Name} must have a LeaseDuration over {DataMigrationRunner.MaxPacing}, the longest wait between batches.");
        }

        _ = Columns;
        return this;

        void Check(string setting, int value, int max)
        {
            if (value < 1 || value > max)
            {
                throw new InvalidOperationException($"Data migration {Name} must have a {setting} from 1 to {max}, not {value}.");
            }
        }
    }
}

/// <param name="NonOutputs">Every property but the outputs, which the transform mustn't change.</param>
internal record DataMigrationColumns(PropertyInfo[] Inputs, PropertyInfo[] Outputs, PropertyInfo[] NonOutputs);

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

    internal override Type EntityType => typeof(TEntity);

    internal override DataMigrationColumns Columns => field ??= SelectColumns();

    private DataMigrationColumns SelectColumns()
    {
        var all = typeof(TEntity).GetProperties(BindingFlags.Public | BindingFlags.Instance);
        var inputs = Selected(Inputs);
        var outputs = Selected(Outputs);
        var unused = all.Select(p => p.Name).Except([nameof(IDataMigrationEntity.Id), .. inputs, .. outputs]).ToList();
        if (unused.Count > 0)
        {
            throw new InvalidOperationException(
                $"Data migration {Name} reads {string.Join(", ", unused)} but neither inputs nor outputs it.");
        }

        return new(Of(inputs), Of(outputs), all.Where(p => !outputs.Contains(p.Name)).ToArray());

        PropertyInfo[] Of(List<string> names) => names.Select(name => all.Single(p => p.Name == name)).ToArray();

        List<string> Selected(Expression<Func<TEntity, object?>> selector)
        {
            var body = selector.Body is UnaryExpression { NodeType: ExpressionType.Convert } convert
                ? convert.Operand
                : selector.Body;
            IEnumerable<Expression> members = body is NewExpression create ? create.Arguments : [body];
            var names = members.Select(member =>
                    member is MemberExpression { Member: PropertyInfo property } access && access.Expression == selector.Parameters[0]
                        ? property.Name
                        : throw new InvalidOperationException(
                            $"Data migration {Name} must select properties, like t => t.Foo or t => new {{ t.Foo, t.Bar }}, not {selector}."))
                .Distinct().ToList();

            if (names.Count == 0 || names.Contains(nameof(IDataMigrationEntity.Id)))
            {
                throw new InvalidOperationException(
                    $"Data migration {Name} must select at least one property besides Id, which is always read, not {selector}.");
            }

            return names;
        }
    }
}
