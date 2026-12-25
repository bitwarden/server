using System.Reflection;
using System.Runtime.InteropServices;
using BenchmarkDotNet.Attributes;
using Bit.Core.Entities;
using Bit.Core.Repositories;
using Bit.Core.Vault.Models.Data;
using Bit.Core.Vault.Queries;
using Bit.Core.Vault.Repositories;

namespace Bit.MicroBenchmarks.Core.Vault;

/// <summary>
/// Measures the in-memory work <see cref="OrganizationCiphersQuery"/> does on top of its repository calls.
/// The repositories are stubbed with pre-completed tasks, so the numbers are the CPU and allocation cost the
/// API pays per request once the database has answered.
/// </summary>
[MemoryDiagnoser]
public class OrganizationCiphersQueryTests
{
    private const int _personalCiphers = 200;
    private const int _collections = 50;

    private static readonly Guid _organizationId = Guid.Parse("b0d5b5a8-6a0f-4f9e-8d0c-1f0e2c3d4e5f");
    private static readonly Guid _userId = Guid.Parse("7a1c0b8e-2d3f-4a5b-9c6d-0e1f2a3b4c5d");

    private OrganizationCiphersQuery _sut = null!;
    private Guid[] _managedCollectionIds = null!;

    /// <summary>Ciphers owned by the organization.</summary>
    [Params(100, 1_000, 10_000)]
    public int OrganizationCiphers { get; set; }

    /// <summary>Share of the organization's ciphers the calling member can reach through collections.</summary>
    [Params(25, 100)]
    public int VisiblePercent { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        var random = new Random(1234);
        var collectionIds = Enumerable.Range(0, _collections).Select(_ => NextGuid(random)).ToArray();
        _managedCollectionIds = collectionIds.Take(_collections * VisiblePercent / 100).ToArray();

        var organizationCiphers = Enumerable.Range(0, OrganizationCiphers)
            .Select(_ => new CipherOrganizationDetails { Id = NextGuid(random), OrganizationId = _organizationId })
            .ToList();

        // Every cipher is in one collection, every other cipher in a second one.
        var collectionCiphers = new List<CollectionCipher>(OrganizationCiphers * 3 / 2);
        for (var i = 0; i < organizationCiphers.Count; i++)
        {
            var first = random.Next(_collections);
            collectionCiphers.Add(new CollectionCipher
            {
                CipherId = organizationCiphers[i].Id,
                CollectionId = collectionIds[first]
            });
            if (i % 2 == 0)
            {
                collectionCiphers.Add(new CollectionCipher
                {
                    CipherId = organizationCiphers[i].Id,
                    CollectionId = collectionIds[(first + 1 + random.Next(_collections - 1)) % _collections]
                });
            }
        }
        // The database gives no ordering guarantee relative to the cipher list.
        random.Shuffle(CollectionsMarshal.AsSpan(collectionCiphers));

        // What the member's vault contains: personal items plus the visible share of the organization's.
        var userCiphers = Enumerable.Range(0, _personalCiphers)
            .Select(_ => new CipherDetails { Id = NextGuid(random), UserId = _userId })
            .Concat(organizationCiphers
                .Take(OrganizationCiphers * VisiblePercent / 100)
                .Select(c => new CipherDetails { Id = c.Id, OrganizationId = _organizationId }))
            .ToList();

        var cipherRepository = StubRepository.Create<ICipherRepository>(new Dictionary<string, object>
        {
            [nameof(ICipherRepository.GetManyByUserIdAsync)] =
                Task.FromResult<ICollection<CipherDetails>>(userCiphers),
            [nameof(ICipherRepository.GetManyOrganizationDetailsByOrganizationIdAsync)] =
                Task.FromResult<ICollection<CipherOrganizationDetails>>(organizationCiphers),
        });
        var collectionCipherRepository = StubRepository.Create<ICollectionCipherRepository>(
            new Dictionary<string, object>
            {
                [nameof(ICollectionCipherRepository.GetManySharedByOrganizationIdAsync)] =
                    Task.FromResult<ICollection<CollectionCipher>>(collectionCiphers),
                [nameof(ICollectionCipherRepository.GetManyByOrganizationIdAsync)] =
                    Task.FromResult<ICollection<CollectionCipher>>(collectionCiphers),
            });

        _sut = new OrganizationCiphersQuery(cipherRepository, collectionCipherRepository);
    }

    [Benchmark]
    public async Task<int> GetOrganizationCiphersForUser()
    {
        var ciphers = await _sut.GetOrganizationCiphersForUser(_organizationId, _userId);
        return Consume(ciphers.Select(c => c.CollectionIds));
    }

    [Benchmark]
    public async Task<int> GetOrganizationCiphersByCollectionIds()
    {
        var ciphers = await _sut.GetOrganizationCiphersByCollectionIds(_organizationId, _managedCollectionIds);
        return Consume(ciphers.Select(c => c.CollectionIds));
    }

    // The queries return lazy sequences, so enumerate them the way response serialization would.
    private static int Consume(IEnumerable<IEnumerable<Guid>> collectionIdsByCipher)
    {
        var count = 0;
        foreach (var collectionIds in collectionIdsByCipher)
        {
            foreach (var _ in collectionIds)
            {
                count++;
            }
        }
        return count;
    }

    private static Guid NextGuid(Random random)
    {
        Span<byte> bytes = stackalloc byte[16];
        random.NextBytes(bytes);
        return new Guid(bytes);
    }

    /// <summary>
    /// Answers the named repository methods with a canned result and throws for everything else, so the
    /// benchmark does not have to implement (and keep up with) the whole repository interface.
    /// </summary>
    public class StubRepository : DispatchProxy
    {
        private Dictionary<string, object> _results = null!;

        public static T Create<T>(Dictionary<string, object> results) where T : class
        {
            var proxy = Create<T, StubRepository>();
            ((StubRepository)(object)proxy)._results = results;
            return proxy;
        }

        protected override object Invoke(MethodInfo? targetMethod, object?[]? args) =>
            _results.TryGetValue(targetMethod!.Name, out var result)
                ? result
                : throw new NotSupportedException(targetMethod.Name);
    }
}
