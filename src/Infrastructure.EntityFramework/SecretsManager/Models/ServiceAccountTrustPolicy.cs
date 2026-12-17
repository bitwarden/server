#nullable enable

using AutoMapper;

namespace Bit.Infrastructure.EntityFramework.SecretsManager.Models;

public class ServiceAccountTrustPolicy : Core.SecretsManager.Entities.ServiceAccountTrustPolicy
{
    public virtual ServiceAccount? ServiceAccount { get; set; }
}

public class ServiceAccountTrustPolicyMapperProfile : Profile
{
    public ServiceAccountTrustPolicyMapperProfile()
    {
        CreateMap<Core.SecretsManager.Entities.ServiceAccountTrustPolicy, ServiceAccountTrustPolicy>().ReverseMap();
    }
}
