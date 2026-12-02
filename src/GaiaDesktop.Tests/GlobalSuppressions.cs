using System.Diagnostics.CodeAnalysis;

[assembly: SuppressMessage(
    "Naming",
    "CA1707:Identifiers should not contain underscores",
    Justification = "Test methods intentionally use Method_Scenario_ExpectedResult names for readable test output.",
    Scope = "namespaceanddescendants",
    Target = "~N:GaiaDesktop.Tests")]
