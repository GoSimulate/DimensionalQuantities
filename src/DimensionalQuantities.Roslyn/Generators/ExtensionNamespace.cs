using System.Text;
using Microsoft.CodeAnalysis.Diagnostics;

namespace DimensionalQuantities.Roslyn.Generators;

internal readonly record struct ExtensionNamespace
{
	private const string Root = "DimensionalQuantities.Generated";
	private readonly string? _name;

	private ExtensionNamespace(string assemblyName)
	{
		// Encode the whole name so distinct assembly names remain distinct C# identifiers.
		string suffix = BitConverter.ToString(Encoding.UTF8.GetBytes(assemblyName)).Replace("-", "");
		_name = $"{Root}.A{suffix}";
	}

	public string Name => _name ?? Root;

	public static ExtensionNamespace FromOptions(AnalyzerConfigOptions options) =>
		options.TryGetValue("build_property.AssemblyName", out string? assemblyName) && !string.IsNullOrEmpty(assemblyName)
			? new(assemblyName)
			: default;
}
