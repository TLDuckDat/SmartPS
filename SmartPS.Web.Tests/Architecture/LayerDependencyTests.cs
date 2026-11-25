using NetArchTest.Rules;
using SmartPS.Data;
using SmartPS.Web.Application.Common.Results;
using SmartPS.Web.Infrastructure;

namespace SmartPS.Web.Tests.Architecture;

/// <summary>Quy tắc phụ thuộc giữa các layer (ARCHITECTURE.md §2.1, T-SEC-16).</summary>
public sealed class LayerDependencyTests
{
    private static readonly System.Reflection.Assembly Core = typeof(SmartPsDbContext).Assembly;
    private static readonly System.Reflection.Assembly Application = typeof(Result).Assembly;
    private static readonly System.Reflection.Assembly Infrastructure = typeof(WebInfrastructureServiceCollectionExtensions).Assembly;

    [Fact]
    public void Application_does_not_depend_on_http_or_infrastructure()
    {
        var result = Types.InAssembly(Application)
            .ShouldNot().HaveDependencyOnAny("Microsoft.AspNetCore", "SmartPS.Web.Infrastructure", "SmartPS.Web.Api")
            .GetResult();

        result.IsSuccessful.ShouldBeTrue(string.Join(", ", result.FailingTypeNames ?? []));
    }

    [Fact]
    public void Infrastructure_does_not_depend_on_the_api()
    {
        var result = Types.InAssembly(Infrastructure)
            .ShouldNot().HaveDependencyOn("SmartPS.Web.Api")
            .GetResult();

        result.IsSuccessful.ShouldBeTrue(string.Join(", ", result.FailingTypeNames ?? []));
    }

    [Fact]
    public void Core_does_not_know_about_the_web()
    {
        var result = Types.InAssembly(Core)
            .ShouldNot().HaveDependencyOnAny("SmartPS.Web", "Microsoft.AspNetCore", "System.Windows")
            .GetResult();

        result.IsSuccessful.ShouldBeTrue(string.Join(", ", result.FailingTypeNames ?? []));
    }

    [Fact]
    public void Use_case_handlers_are_sealed()
    {
        var result = Types.InAssembly(Application)
            .That().HaveNameEndingWith("Handler")
            .Should().BeSealed()
            .GetResult();

        result.IsSuccessful.ShouldBeTrue(string.Join(", ", result.FailingTypeNames ?? []));
    }
}
