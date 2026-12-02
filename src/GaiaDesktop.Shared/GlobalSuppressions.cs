using System.Diagnostics.CodeAnalysis;

[assembly: SuppressMessage(
    "Naming",
    "CA1716:Identifiers should not match keywords",
    Justification = "GaiaDesktop.Shared is an established C# namespace used by XAML and all desktop assemblies; renaming it would be a breaking compatibility change.",
    Scope = "namespaceanddescendants",
    Target = "~N:GaiaDesktop.Shared")]
