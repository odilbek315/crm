using NetArchTest.Rules;
using Xunit;

namespace Crm.ArchitectureTests;

public class LayerTests
{
    private static readonly System.Reflection.Assembly Kernel = typeof(Crm.SharedKernel.TenantContext).Assembly;
    private static readonly System.Reflection.Assembly Identity = typeof(Crm.Modules.Identity.AuthOptions).Assembly;
    private static readonly System.Reflection.Assembly Access = typeof(Crm.Modules.Access.AccessStore).Assembly;

    [Fact]
    public void SharedKernel_does_not_depend_on_infrastructure_modules_or_api()
    {
        var r = Types.InAssembly(Kernel).ShouldNot().HaveDependencyOnAny("Crm.Infrastructure", "Crm.Api", "Crm.Modules").GetResult();
        Assert.True(r.IsSuccessful);
    }

    /// <summary>Modullar bir-biriga bevosita bog'lanmaydi: faqat SharedKernel'dagi interfeyslar orqali.</summary>
    [Fact]
    public void Identity_does_not_depend_on_other_modules()
    {
        var r = Types.InAssembly(Identity).ShouldNot().HaveDependencyOnAny("Crm.Modules.Access", "Crm.Api").GetResult();
        Assert.True(r.IsSuccessful, string.Join(", ", r.FailingTypeNames ?? []));
    }

    [Fact]
    public void Access_does_not_depend_on_other_modules()
    {
        var r = Types.InAssembly(Access).ShouldNot().HaveDependencyOnAny("Crm.Modules.Identity", "Crm.Api").GetResult();
        Assert.True(r.IsSuccessful, string.Join(", ", r.FailingTypeNames ?? []));
    }
}
