using Crm.SharedKernel;
using Microsoft.Extensions.DependencyInjection;

namespace Crm.Modules.Access;

public static class AccessServiceExtensions
{
    public static IServiceCollection AddAccessModule(this IServiceCollection s)
    {
        s.AddSingleton<AccessStore>();
        s.AddSingleton<AccessService>();
        s.AddSingleton<IAccessService>(sp => sp.GetRequiredService<AccessService>());
        s.AddSingleton<PlanService>();
        s.AddSingleton<IPlanService>(sp => sp.GetRequiredService<PlanService>());
        return s;
    }
}
