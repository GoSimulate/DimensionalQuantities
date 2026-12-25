using System.Collections.Immutable;
using System.Text;
using DimensionalQuantities.Roslyn.Discovery;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace DimensionalQuantities.Roslyn.Generators;

[Generator]
public sealed class QuantityGenerator : IIncrementalGenerator
{
	public void Initialize(IncrementalGeneratorInitializationContext context)
	{
		QuantityGenerationPlan defaultPlan = DefaultQuantityDiscovery.Discover();
		IncrementalValueProvider<ExtensionNamespace> extensionNamespaces = context.AnalyzerConfigOptionsProvider
			.Select(static (options, _) => ExtensionNamespace.FromOptions(options.GlobalOptions));

		// Other generators need to bind the catalogue before discovery, once MSBuild options are available.
#pragma warning disable RSEXPERIMENTAL007
		context.RegisterPreCompilationSourceOutput(extensionNamespaces, (output, extensionNamespace) =>
		{
			foreach (GeneratedSource source in DiscoverySourceComposer.ComposeDefaults(defaultPlan, extensionNamespace))
			{
				output.AddSource(source.HintName, SourceText.From(source.Text, Encoding.UTF8));
			}
		});
#pragma warning restore RSEXPERIMENTAL007

		IncrementalValuesProvider<INamedTypeSymbol> providers = UnitProviderGenerationCoordinator.FindProviders(context);
		IncrementalValuesProvider<SyntaxTree> inputTrees = context.SyntaxProvider.CreateSyntaxProvider(
			static (node, _) => node is CompilationUnitSyntax unit && IsDiscoveryInputTree(unit.SyntaxTree),
			static (syntaxContext, _) => syntaxContext.Node.SyntaxTree);
		context.RegisterSourceOutput(context.CompilationProvider.Combine(inputTrees.Collect())
			.Combine(providers.Collect().Combine(extensionNamespaces)), (output, input) =>
		{
			(Compilation compilation, ImmutableArray<SyntaxTree> sourceTrees) = input.Left;
			(ImmutableArray<INamedTypeSymbol> unitProviders, ExtensionNamespace extensionNamespace) = input.Right;
			CSharpCompilation original = (CSharpCompilation)compilation;
			ImmutableArray<GeneratedSource> providerSources = UnitProviderGenerationCoordinator.Generate(original, unitProviders, output.ReportDiagnostic);
			foreach (GeneratedSource source in providerSources)
			{
				output.AddSource(source.HintName, SourceText.From(source.Text, Encoding.UTF8));
			}

			CSharpCompilation withProviders = original.AddGeneratedSources(providerSources);
			output.AddSource("UnitAliases.g.cs", SourceText.From(UnitAliasSourceEmitter.Emit(withProviders, defaultPlan, extensionNamespace), Encoding.UTF8));
			foreach (Diagnostic diagnostic in GenerationDiagnostics.FindInvalidEnglishExponents(original, sourceTrees, output.CancellationToken))
			{
				output.ReportDiagnostic(diagnostic);
			}

			QuantityDiscoveryResult result = QuantityDiscoveryCoordinator.Discover(withProviders,
				sourceTrees, defaultPlan, extensionNamespace, output.CancellationToken);
			foreach (Diagnostic diagnostic in AliasCollisionDiagnostics.Find(original, result, sourceTrees, output.CancellationToken))
			{
				output.ReportDiagnostic(diagnostic);
			}

			foreach (GeneratedSource source in result.Sources)
			{
				output.AddSource(source.HintName, SourceText.From(source.Text, Encoding.UTF8));
			}
		});
	}

	private static bool IsDiscoveryInputTree(SyntaxTree tree)
	{
		string path = tree.FilePath.Replace('\\', '/');
		const string generatedPrefix = "/DimensionalQuantities.Roslyn.Generators.QuantityGenerator/";
		return !path.EndsWith(generatedPrefix + "Quantities.g.cs", StringComparison.Ordinal)
			&& !path.EndsWith(generatedPrefix + "DefaultPowers.g.cs", StringComparison.Ordinal)
			&& !path.EndsWith(generatedPrefix + "DefaultPowerMethods.g.cs", StringComparison.Ordinal);
	}
}
