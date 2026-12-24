using System.Collections.Immutable;
using System.Reflection;
using Assembly = System.Reflection.Assembly;
using System.Text;
using DimensionalQuantities.Dimensions;
using DimensionalQuantities.Roslyn.Discovery;
using DimensionalQuantities.Roslyn.Generators;
using DimensionalQuantities.Roslyn.Tests.Framework;
using DimensionalQuantities.TypeSystem;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Emit;
using Microsoft.CodeAnalysis.Text;
using Microsoft.CodeAnalysis.Testing;

namespace DimensionalQuantities.Roslyn.Tests.Generators;

[NotInParallel(nameof(QuantityGeneratorTests))]
public sealed class QuantityGeneratorTests
{
	private static readonly CSharpParseOptions _parseOptions = new(LanguageVersion.Preview);

	[Test]
	public async Task BaseAliasesHaveUnprefixedFactoriesAndAccessors()
	{
		const string source = """
			public static class Consumer
			{
				public static double UseBaseQuantities()
				{
					Length length = Length.FromMetres(1);
					Mass mass = Mass.FromGrams(1000);
					Time time = Time.FromSeconds(1);
					Current current = Current.FromAmps(1);
					Temperature temperature = Temperature.FromKelvin(1);
					AmountOfSubstance amount = AmountOfSubstance.FromMoles(1);
					LuminousIntensity intensity = LuminousIntensity.FromCandelas(1);
					return length.AsMetres() + mass.AsGrams() + time.AsSeconds() + current.AsAmps()
						+ temperature.AsKelvin() + amount.AsMoles() + intensity.AsCandelas();
				}
			}
			""";

		await Compile(source);
	}

	[Test]
	public async Task SemanticPipelineResolvesPostInitialisationQuantityAliasesAndFactories()
	{
		const string source = """
			public static class Consumer
			{
				public static Length Use(Length input) => Length.FromMetres(2);
			}
			""";
		SemanticProbeTest test = new()
		{
			TestBehaviors = TestBehaviors.SkipGeneratedSourcesCheck
		};
		test.TestState.Sources.Add(("Consumer.cs", source));
		await test.RunAsync(TestContext.Current!.Execution.CancellationToken);
		Compilation result = test.Compilation;
		INamedTypeSymbol probe = result.GetTypeByMetadataName("SemanticProbe")!;
		IFieldSymbol aliasResolved = (await Assert.That(await Assert.That(probe.GetMembers("AliasResolved")).HasSingleItem()).IsAssignableTo<IFieldSymbol>())!;
		IFieldSymbol factoryResolved = (await Assert.That(await Assert.That(probe.GetMembers("FactoryResolved")).HasSingleItem()).IsAssignableTo<IFieldSymbol>())!;

		using (Assert.Multiple())
		{
			await Assert.That(aliasResolved.ConstantValue is true).IsTrue();
			await Assert.That(factoryResolved.ConstantValue is true).IsTrue();
		}
	}

	[Test]
	public async Task CatalogueAliasesAreAvailableToConsumers()
	{
		const string source = """
			public static class Consumer
			{
				public static global::System.Type[] Types() =>
				[
					typeof(Area), typeof(Volume), typeof(Frequency), typeof(AngularVelocity), typeof(Density),
					typeof(Pressure), typeof(Stress), typeof(YoungsModulus), typeof(Energy), typeof(Torque),
					typeof(Power), typeof(SpecificPower), typeof(SpecificPowerLoss), typeof(TemperatureCoefficient),
					typeof(PowerDensity), typeof(VolumetricPowerLoss), typeof(Voltage), typeof(Resistance),
					typeof(Inductance), typeof(MagneticFlux), typeof(FluxLinkage), typeof(MagneticFluxDensity),
					typeof(MagneticPolarisation), typeof(RemanentFluxDensity), typeof(MagneticFieldStrength),
					typeof(CoerciveFieldStrength), typeof(CurrentDensity), typeof(Permeability), typeof(Resistivity),
					typeof(Conductivity), typeof(MagneticReluctivity), typeof(MagneticVectorPotential)
				];
			}
			""";

		await Compile(source);
	}

	[Test]
	[Arguments("Length.FromMetres(2) * Length.FromMetres(3)", "Area", 6)]
	[Arguments("Power.FromSiBaseUnit(24) / (Length.FromMetres(2) * Temperature.FromKelvin(3))", "ThermalConductivity", 4)]
	[Arguments("Energy.FromSiBaseUnit(24) / (Mass.FromGrams(2000) * Temperature.FromKelvin(3))", "SpecificHeatCapacity", 4)]
	[Arguments("Current.FromAmps(2) * Current.FromAmps(3)", "CurrentSquared", 6)]
	[Arguments("Current.FromAmps(2) * Current.FromAmps(3) * Resistance.FromSiBaseUnit(4)", "Power", 24)]
	[Arguments("Current.FromAmps(2) * (Current.FromAmps(3) * Resistance.FromSiBaseUnit(4))", "Power", 24)]
	[Arguments("Voltage.FromSiBaseUnit(12) / Current.FromAmps(3)", "Resistance", 4)]
	[Arguments("Current.FromAmps(3) * Time.FromSeconds(2)", "TimeCurrent", 6)]
	[Arguments("(Current.FromAmps(2) * Time.FromSeconds(3)) / Time.FromSeconds(3)", "Current", 2)]
	[Arguments("(Voltage.FromSiBaseUnit(4) * Current.FromAmps(3)) / Current.FromAmps(2)", "Voltage", 6)]
	[Arguments("Current.FromAmps(3) * 2d", "Current", 6)]
	[Arguments("2 * Current.FromAmps(3)", "Current", 6)]
	[Arguments("Current.FromAmps(6) / 2f", "Current", 3)]
	[Arguments("2d / Time.FromSeconds(4)", "Frequency", 0.5)]
	[Arguments("2f / Current.FromAmps(4)", "InverseCurrent", 0.5)]
	[Arguments("(2 / Current.FromAmps(4)) * Time.FromSeconds(3)", "TimePerCurrent", 1.5)]
	[Arguments("(Current.FromAmps(2) * 2) * Current.FromAmps(3)", "CurrentSquared", 12)]
	[Arguments("2 * (Current.FromAmps(2) * Current.FromAmps(3))", "CurrentSquared", 12)]
	[Arguments("(Current.FromAmps(2) * Current.FromAmps(3)) / 2", "CurrentSquared", 3)]
	[Arguments("(2 + 3) * Current.FromAmps(2) * Current.FromAmps(3)", "CurrentSquared", 30)]
	[Arguments("(2 * 3) * Current.FromAmps(2) * Current.FromAmps(3)", "CurrentSquared", 36)]
	public async Task QuantityArithmeticProducesTheExpectedTypeAndSiMagnitude(string arithmetic, string resultType, double expected)
	{
		string expression = $"(({resultType})({arithmetic})).AsSiBaseUnit()";
		double result = await Evaluate<double>(expression);

		await Assert.That(result).IsEqualTo(expected);
	}

	[Test]
	public async Task QuantityArithmeticAcceptsTypedMethodParametersAndReturns()
	{
		const string source = """
			public static class Consumer
			{
				public static Area Multiply(Length left, Length right) => left * right;
				public static Voltage Divide(Power power, Current current) => power / current;
				public static InverseCurrent Invert(double numerator, Current current) => numerator / current;
			}
			""";

		await Compile(source);
	}

	[Test]
	public async Task RepeatedConsumerOperationIsEmittedOnce()
	{
		const string source = """
			public static class Consumer
			{
				public static Area First(Length left, Length right) => left * right;
				public static Area Second(Length left, Length right) => left * right;
			}
			""";
		CSharpCompilation compilation = await Compile(source);
		INamedTypeSymbol extensions = compilation.GetTypeByMetadataName("DimensionalQuantities.Generated.ArithmeticExtensions")!;
		await Assert.That(extensions.GetMembers().OfType<IMethodSymbol>()).HasSingleItem(method => method.MetadataName == "op_Multiply");
	}


	[Test]
	public async Task ArithmeticReadsFieldAndMethodReturnTypes()
	{
		const string source = """
			public static class Consumer
			{
				public static Current Input = Current.FromAmps(2);
				public static Resistance GetResistance() => Resistance.FromSiBaseUnit(4);
				public static Power Calculate() => Input * Input * GetResistance();
			}
			""";
		await Compile(source);
	}

	[Test]
	public async Task DimensionPreservingScalarArithmeticUsesCoreOperatorsOnly()
	{
		const string source = """
			public static class Consumer
			{
				public static Current Scale(Current original, double factor) => factor * original / 2;
			}
			""";
		CSharpCompilation compilation = await Compile(source);

		await Assert.That(compilation.GetTypeByMetadataName("DimensionalQuantities.Generated.ArithmeticExtensions")).IsNull();
	}

	[Test]
	public async Task GeneratorRefreshesArithmeticAfterAddingEditingAndRemovingConsumerTrees()
	{
		const string firstSource = """
			public static class Consumer
			{
				public static LengthCurrent Value() => Current.FromAmps(2) * Length.FromMetres(3);
			}
			""";
		const string addedSource = """
			public static class Added
			{
				public static LengthTime Value() => Length.FromMetres(2) * Time.FromSeconds(3);
			}
			""";
		const string editedSource = """
			public static class Consumer
			{
				public static Resistance Value() => Voltage.FromSiBaseUnit(12) / Current.FromAmps(3);
			}
			""";
		CSharpCompilation initialInput = CreateInputCompilation(firstSource);
		SyntaxTree initialTree = (await Assert.That(initialInput.SyntaxTrees).HasSingleItem());
		SyntaxTree addedTree = CSharpSyntaxTree.ParseText(addedSource, _parseOptions, path: "Added.cs", cancellationToken: TestContext.Current!.Execution.CancellationToken);
		SyntaxTree editedTree = CSharpSyntaxTree.ParseText(editedSource, _parseOptions, path: "Consumer.cs", cancellationToken: TestContext.Current!.Execution.CancellationToken);
		GeneratorDriver driver = CSharpGeneratorDriver.Create([new QuantityGenerator().AsSourceGenerator()], parseOptions: _parseOptions);

		driver = driver.RunGeneratorsAndUpdateCompilation(initialInput, out Compilation firstOutput, out ImmutableArray<Diagnostic> firstDiagnostics,
			TestContext.Current!.Execution.CancellationToken);
		using (Assert.Multiple())
		{
			await Assert.That(firstDiagnostics).IsEmpty();
			await Assert.That(firstOutput.GetDiagnostics(TestContext.Current!.Execution.CancellationToken).Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)).IsEmpty();
			await Assert.That(firstOutput.GetTypeByMetadataName("DimensionalQuantities.Generated.LengthCurrentExtensions")).IsNotNull();
		}

		CSharpCompilation addedInput = initialInput.AddSyntaxTrees(addedTree);
		driver = driver.RunGeneratorsAndUpdateCompilation(addedInput, out Compilation addedOutput, out ImmutableArray<Diagnostic> addedDiagnostics,
			TestContext.Current!.Execution.CancellationToken);
		using (Assert.Multiple())
		{
			await Assert.That(addedDiagnostics).IsEmpty();
			await Assert.That(addedOutput.GetDiagnostics(TestContext.Current!.Execution.CancellationToken).Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)).IsEmpty();
			await Assert.That(addedOutput.GetTypeByMetadataName("DimensionalQuantities.Generated.LengthCurrentExtensions")).IsNotNull();
			await Assert.That(addedOutput.GetTypeByMetadataName("DimensionalQuantities.Generated.LengthTimeExtensions")).IsNotNull();
		}

		CSharpCompilation editedInput = addedInput.ReplaceSyntaxTree(initialTree, editedTree);
		driver = driver.RunGeneratorsAndUpdateCompilation(editedInput, out Compilation editedOutput, out ImmutableArray<Diagnostic> editedDiagnostics,
			TestContext.Current!.Execution.CancellationToken);
		Dimension length = new(Length: 1);
		Dimension time = new(Time: 1);
		Dimension lengthTime = new(Length: 1, Time: 1);
		Dimension voltage = new(Length: 2, Mass: 1, Time: -3, ElectricCurrent: -1);
		Dimension current = new(ElectricCurrent: 1);
		Dimension resistance = new(Length: 2, Mass: 1, Time: -3, ElectricCurrent: -2);
		ArithmeticOperation addedOperation = new(ArithmeticOperationKind.Multiply, length, time, lengthTime);
		ArithmeticOperation editedOperation = new(ArithmeticOperationKind.Divide, voltage, current, resistance);
		ArithmeticOperation[] editedOperators = ReadOperators(editedOutput);
		using (Assert.Multiple())
		{
			await Assert.That(editedDiagnostics).IsEmpty();
			await Assert.That(editedOutput.GetDiagnostics(TestContext.Current!.Execution.CancellationToken).Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)).IsEmpty();
			await Assert.That(editedOutput.GetTypeByMetadataName("DimensionalQuantities.Generated.LengthCurrentExtensions")).IsNull();
			await Assert.That(editedOutput.GetTypeByMetadataName("DimensionalQuantities.Generated.LengthTimeExtensions")).IsNotNull();
			await Assert.That(editedOperators.Length).IsEqualTo(2);
			await Assert.That(editedOperators).Contains(addedOperation);
			await Assert.That(editedOperators).Contains(editedOperation);
		}

		CSharpCompilation removedInput = editedInput.RemoveSyntaxTrees(addedTree);
		driver = driver.RunGeneratorsAndUpdateCompilation(removedInput, out Compilation removedOutput, out ImmutableArray<Diagnostic> removedDiagnostics,
			TestContext.Current!.Execution.CancellationToken);
		ArithmeticOperation[] removedOperators = ReadOperators(removedOutput);
		using (Assert.Multiple())
		{
			await Assert.That(removedDiagnostics).IsEmpty();
			await Assert.That(removedOutput.GetDiagnostics(TestContext.Current!.Execution.CancellationToken).Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)).IsEmpty();
			await Assert.That(removedOutput.GetTypeByMetadataName("DimensionalQuantities.Generated.LengthCurrentExtensions")).IsNull();
			await Assert.That(removedOutput.GetTypeByMetadataName("DimensionalQuantities.Generated.LengthTimeExtensions")).IsNull();
			await Assert.That((await Assert.That(removedOperators).HasSingleItem())).IsEqualTo(editedOperation);
		}

		CSharpCompilation emptyInput = removedInput.RemoveSyntaxTrees(editedTree);
		driver.RunGeneratorsAndUpdateCompilation(emptyInput, out Compilation emptyOutput, out ImmutableArray<Diagnostic> emptyDiagnostics,
			TestContext.Current!.Execution.CancellationToken);
		using (Assert.Multiple())
		{
			await Assert.That(emptyDiagnostics).IsEmpty();
			await Assert.That(emptyOutput.GetDiagnostics(TestContext.Current!.Execution.CancellationToken).Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)).IsEmpty();
			await Assert.That(emptyOutput.GetTypeByMetadataName("DimensionalQuantities.Generated.ArithmeticExtensions")).IsNull();
			await Assert.That(emptyOutput.GetTypeByMetadataName("DimensionalQuantities.Generated.LengthCurrentExtensions")).IsNull();
			await Assert.That(emptyOutput.GetTypeByMetadataName("DimensionalQuantities.Generated.LengthTimeExtensions")).IsNull();
		}
	}

	[Test]
	public async Task GeneratorIgnoresUnrelatedAndIncompleteArithmetic()
	{
		const string source = """
			public static class Consumer
			{
				public static int Number(int left, int right) => left * right;
				public static object Incomplete(Length length) => length * {|#0:Missing|};
			}
			""";
		QuantityGeneratorTest test = new()
		{
			TestBehaviors = TestBehaviors.SkipGeneratedSourcesCheck
		};
		test.TestState.Sources.Add(("Consumer.cs", source));
		test.ExpectedDiagnostics.Add(DiagnosticResult.CompilerError("CS0103").WithLocation(0));
		await test.RunAsync(TestContext.Current!.Execution.CancellationToken);
		Compilation output = test.Compilation;

		await Assert.That(output.GetTypeByMetadataName("DimensionalQuantities.Generated.ArithmeticExtensions")).IsNull();
	}


	[Test]
	public async Task LocalInitialiserEditsRefreshDependentOperatorsAndRemoveObsoleteOutput()
	{
		const string source = """
			public static class Consumer
			{
				public static double Value(Current current, Length length, Time time)
				{
					var product = current * length;
					var result = product * time;
					return result.AsSiBaseUnit();
				}
			}
			""";
		string editedSource = source.Replace("current * length", "length * length", StringComparison.Ordinal);
		const string removedSource = """
			public static class Consumer
			{
				public static double Value() => 0;
			}
			""";
		CSharpCompilation input = CreateInputCompilation(source);
		SyntaxTree originalTree = (await Assert.That(input.SyntaxTrees).HasSingleItem());
		SyntaxTree editedTree = CSharpSyntaxTree.ParseText(editedSource, _parseOptions, path: "Consumer.cs", cancellationToken: TestContext.Current!.Execution.CancellationToken);
		SyntaxTree removedTree = CSharpSyntaxTree.ParseText(removedSource, _parseOptions, path: "Consumer.cs", cancellationToken: TestContext.Current!.Execution.CancellationToken);
		GeneratorDriver driver = CSharpGeneratorDriver.Create([new QuantityGenerator().AsSourceGenerator()], parseOptions: _parseOptions);
		Dimension current = new(ElectricCurrent: 1);
		Dimension lengthCurrent = new(Length: 1, ElectricCurrent: 1);
		Dimension length = new(Length: 1);
		Dimension area = new(Length: 2);
		Dimension time = new(Time: 1);
		ArithmeticOperation[] originalExpected =
		[
			new(ArithmeticOperationKind.Multiply, current, length, lengthCurrent),
			new(ArithmeticOperationKind.Multiply, lengthCurrent, time, new(Length: 1, Time: 1, ElectricCurrent: 1))
		];
		ArithmeticOperation[] editedExpected =
		[
			new(ArithmeticOperationKind.Multiply, length, length, area),
			new(ArithmeticOperationKind.Multiply, area, time, new(Length: 2, Time: 1))
		];

		driver = driver.RunGeneratorsAndUpdateCompilation(input, out Compilation originalOutput, out ImmutableArray<Diagnostic> originalDiagnostics, TestContext.Current!.Execution.CancellationToken);
		using (Assert.Multiple())
		{
			await Assert.That(originalDiagnostics).IsEmpty();
			await Assert.That(originalOutput.GetDiagnostics(TestContext.Current!.Execution.CancellationToken).Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)).IsEmpty();
			await Assert.That(ReadOperators(originalOutput)).IsEquivalentTo(originalExpected, TUnit.Assertions.Enums.CollectionOrdering.Matching);
		}

		CSharpCompilation editedInput = input.ReplaceSyntaxTree(originalTree, editedTree);
		driver = driver.RunGeneratorsAndUpdateCompilation(editedInput, out Compilation editedOutput, out ImmutableArray<Diagnostic> editedDiagnostics, TestContext.Current!.Execution.CancellationToken);
		using (Assert.Multiple())
		{
			await Assert.That(editedDiagnostics).IsEmpty();
			await Assert.That(editedOutput.GetDiagnostics(TestContext.Current!.Execution.CancellationToken).Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)).IsEmpty();
			await Assert.That(ReadOperators(editedOutput)).IsEquivalentTo(editedExpected, TUnit.Assertions.Enums.CollectionOrdering.Matching);
			await Assert.That(editedOutput.GetTypeByMetadataName("DimensionalQuantities.Generated.LengthCurrentExtensions")).IsNull();
			await Assert.That(editedOutput.GetTypeByMetadataName("DimensionalQuantities.Generated.LengthTimeCurrentExtensions")).IsNull();
		}

		CSharpCompilation removedInput = editedInput.ReplaceSyntaxTree(editedTree, removedTree);
		driver.RunGeneratorsAndUpdateCompilation(removedInput, out Compilation removedOutput, out ImmutableArray<Diagnostic> removedDiagnostics, TestContext.Current!.Execution.CancellationToken);
		using (Assert.Multiple())
		{
			await Assert.That(removedDiagnostics).IsEmpty();
			await Assert.That(removedOutput.GetDiagnostics(TestContext.Current!.Execution.CancellationToken).Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)).IsEmpty();
			await Assert.That(removedOutput.GetTypeByMetadataName("DimensionalQuantities.Generated.ArithmeticExtensions")).IsNull();
			await Assert.That(removedOutput.GetTypeByMetadataName("DimensionalQuantities.Generated.LengthSquaredTimeExtensions")).IsNull();
		}
	}


	[Test]
	[Arguments("Current.FromAmps(2) + Current.FromMilliAmps(500)", "AsAmps", 2.5)]
	[Arguments("Current.FromAmps(2) - Current.FromMilliAmps(500)", "AsAmps", 1.5)]
	[Arguments("-Current.FromMilliAmps(500)", "AsAmps", -0.5)]
	[Arguments("Energy.FromSiBaseUnit(2) + Torque.FromSiBaseUnit(3)", "AsSiBaseUnit", 5)]
	public async Task SameDimensionArithmeticUsesCoreOperatorsWithoutGeneratedOverloads(string expression, string accessor, double expected)
	{
		string source = $$"""
			public static class Consumer
			{
				public static double Value() => ({{expression}}).{{accessor}}();
			}
			""";
		CSharpCompilation compilation = await Compile(source);
		double result = await EvaluateCompilation<double>(compilation);

		using (Assert.Multiple())
		{
			await Assert.That(result).IsEqualTo(expected);
			await Assert.That(compilation.GetTypeByMetadataName("DimensionalQuantities.Generated.ArithmeticExtensions")).IsNull();
		}
	}

	[Test]
	[Arguments("firstSquared + secondSquared", 52)]
	[Arguments("firstSquared - secondSquared", 20)]
	[Arguments("-firstSquared", -36)]
	public async Task SameDimensionArithmeticThroughInferredLocalsCompilesAndExecutes(string expression, double expected)
	{
		string source = $$"""
			public static class Consumer
			{
				public static double Value()
				{
					Current first = Current.FromAmps(3);
					Current second = Current.FromAmps(2);
					Resistance resistance = Resistance.FromSiBaseUnit(4);
					var firstSquared = first * first;
					var secondSquared = second * second;
					var combined = {{expression}};
					var heating = combined * resistance;
					return ((Power)heating).AsSiBaseUnit();
				}
			}
			""";
		double result = await EvaluateSource<double>(source);

		await Assert.That(result).IsEqualTo(expected);
	}

	[Test]
	[Arguments("((Current.FromAmps(3) * Current.FromAmps(3) + Current.FromAmps(2) * Current.FromAmps(2)) * Resistance.FromSiBaseUnit(4)).AsSiBaseUnit()", 52)]
	[Arguments("((Current.FromAmps(3) * Current.FromAmps(3) - Current.FromAmps(2) * Current.FromAmps(2)) * Resistance.FromSiBaseUnit(4)).AsSiBaseUnit()", 20)]
	[Arguments("(-(Current.FromAmps(3) * Current.FromAmps(3))).AsSiBaseUnit()", -9)]
	public async Task SameDimensionArithmeticAroundNestedProductsCompilesAndExecutes(string expression, double expected)
	{
		double result = await Evaluate<double>(expression);

		await Assert.That(result).IsEqualTo(expected);
	}

	[Test]
	[Arguments("current + length")]
	[Arguments("current - length")]
	[Arguments("current + 2")]
	[Arguments("2 - current")]
	public async Task InvalidSameDimensionArithmeticRemainsACompilerError(string expression)
	{
		string source = $$"""
			public static class Consumer
			{
				public static object Value(Current current, Length length) => {|#0:{{expression}}|};
			}
			""";
		QuantityGeneratorTest test = new()
		{
			TestBehaviors = TestBehaviors.SkipGeneratedSourcesCheck
		};
		test.TestState.Sources.Add(("Consumer.cs", source));
		test.ExpectedDiagnostics.Add(DiagnosticResult.CompilerError("CS0019").WithLocation(0));
		await test.RunAsync(TestContext.Current!.Execution.CancellationToken);
		Diagnostic[] errors = test.Compilation.GetDiagnostics(TestContext.Current!.Execution.CancellationToken)
			.Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).ToArray();

		await Assert.That((await Assert.That(errors).HasSingleItem()).Id).IsEqualTo("CS0019");
	}

	[Test]
	[Arguments("Length.FromMetres(3) / Length.FromMilliMetres(500)", 6)]
	[Arguments("Energy.FromSiBaseUnit(6) / Torque.FromSiBaseUnit(2)", 3)]
	[Arguments("Current.FromAmps(3) * (2 / Current.FromAmps(3))", 2)]
	[Arguments("(2 / Current.FromAmps(3)) * Current.FromAmps(3)", 2)]
	[Arguments("(Current.FromAmps(3) * Current.FromAmps(3)) / (Current.FromAmps(2) * Current.FromAmps(2))", 2.25)]
	[Arguments("(Length.FromMetres(3) / Length.FromMetres(1)) + (Current.FromAmps(4) / Current.FromAmps(2))", 5)]
	public async Task CancelledDimensionsCompileAndExecuteAsDouble(string expression, double expected)
	{
		double result = await Evaluate<double>(expression);

		await Assert.That(result).IsEqualTo(expected);
	}

	[Test]
	[Arguments("var ratio = first / second;", "(ratio * time).AsSeconds()", 6)]
	[Arguments("var firstSquared = first * first; var secondSquared = second * second; var ratio = firstSquared / secondSquared;", "(ratio * time).AsSeconds()", 9)]
	[Arguments("var inverse = 2 / first; var ratio = first * inverse; var copy = ratio;", "(copy * time).AsSeconds()", 8)]
	[Arguments("var inverse = 2 / first; var ratio = first * inverse;", "(time / ratio).AsSeconds()", 2)]
	[Arguments("var inverse = 2 / first; var ratio = first * inverse; var scaled = (ratio + 1) * first;", "(scaled * time).AsSiBaseUnit()", 36)]
	[Arguments("var ratio = first / second; var inverseTime = ratio / time;", "inverseTime.AsSiBaseUnit()", 0.375)]
	public async Task CancelledLocalsCanBeUsedAsScalarOperands(string declarations, string expression, double expected)
	{
		string source = $$"""
			public static class Consumer
			{
				public static double Value()
				{
					Current first = Current.FromAmps(3);
					Current second = Current.FromAmps(2);
					Time time = Time.FromSeconds(4);
					{{declarations}}
					return {{expression}};
				}
			}
			""";
		double result = await EvaluateSource<double>(source);

		await Assert.That(result).IsEqualTo(expected);
	}

	[Test]
	[Arguments("TerminalHex2", 3, 9)]
	[Arguments("TerminalHex3", 3, 27)]
	[Arguments("TerminalHex1", 3, 3)]
	[Arguments("Hex<TerminalHex0, TerminalHex1>", 2, 65536)]
	[Arguments("Negative<TerminalHex2>", 2, 0.25)]
	[Arguments("Fraction<TerminalHex1, TerminalHex2>", 9, 3)]
	[Arguments("Fraction<TerminalHex2, TerminalHex4>", 9, 3)]
	[Arguments("Fraction<TerminalHex1, TerminalHex3>", -8, -2)]
	[Arguments("Fraction<TerminalHex2, TerminalHex3>", -8, 4)]
	[Arguments("Fraction<Negative<TerminalHex1>, TerminalHex3>", -8, -0.5)]
	public async Task EncodedPowersCompileAndExecute(string exponent, double value, double expected)
	{
		string source = $$"""
			using DimensionalQuantities.TypeSystem;
			public static class Consumer
			{
				public static double Value() => Power<{{exponent}}>.Of(Length.FromMetres({{value.ToString(System.Globalization.CultureInfo.InvariantCulture)}})).AsSiBaseUnit();
			}
			""";
		double result = await EvaluateSource<double>(source);

		await Assert.That(Math.Round(result, 12)).IsEqualTo(Math.Round(expected, 12));
	}

	[Test]
	[Arguments("NumberTwo", 3, 9)]
	[Arguments("NumberSeventeen", 2, 131072)]
	[Arguments("NumberMinusTwo", 2, 0.25)]
	[Arguments("NumberHalf", 9, 3)]
	[Arguments("NumberTwoQuarters", 9, 3)]
	[Arguments("NumberTwoOverThree", -8, 4)]
	[Arguments("NumberMinusOneOverThree", -8, -0.5)]
	[Arguments("NumberMillionth", 1, 1)]
	public async Task EnglishPowersCompileAndExecute(string exponent, double value, double expected)
	{
		string source = $$"""
			using DimensionalQuantities.TypeSystem;
			public static class Consumer
			{
				public static double Value() => Power<{{exponent}}>.Of(Length.FromMetres({{value.ToString(System.Globalization.CultureInfo.InvariantCulture)}})).AsSiBaseUnit();
			}
			""";
		double result = await EvaluateSource<double>(source);

		await Assert.That(Math.Round(result, 12)).IsEqualTo(Math.Round(expected, 12));
	}

	[Test]
	public async Task GeneratesEnglishAliasesOnlyWhenUsedByPowerCalls()
	{
		CSharpCompilation unused = await Compile("""
			class Consumer
			{
			}
			""");
		const string source = """
			using DimensionalQuantities.TypeSystem;
			class Consumer
			{
				object Value(Length value) => Power<NumberTwo>.Of(value);
			}
			""";
		CSharpCompilation used = await Compile(source);
		string[] unusedNames = unused.SyntaxTrees.SelectMany(tree => tree.GetCompilationUnitRoot(TestContext.Current!.Execution.CancellationToken).Usings)
			.Where(directive => directive.Alias is not null).Select(directive => directive.Alias!.Name.Identifier.ValueText).ToArray();
		string[] usedNames = used.SyntaxTrees.SelectMany(tree => tree.GetCompilationUnitRoot(TestContext.Current!.Execution.CancellationToken).Usings)
			.Where(directive => directive.Alias is not null).Select(directive => directive.Alias!.Name.Identifier.ValueText).ToArray();
		string[] result = usedNames.Except(unusedNames).ToArray();
		string[] expected = ["NumberTwo"];

		using (Assert.Multiple())
		{
			await Assert.That(unusedNames).DoesNotContain("NumberTwo");
			await Assert.That(unusedNames).DoesNotContain("NumberHalf");
			await Assert.That(result).IsEquivalentTo(expected, TUnit.Assertions.Enums.CollectionOrdering.Matching);
		}
	}

	[Test]
	[Arguments("typeof(NumberTwo)")]
	[Arguments("Power<NumberTwo>.Other(value)")]
	[Arguments("Other.Power<NumberTwo>.Of(value)")]
	public async Task EnglishNamesOutsideSupportedPowerCallsRemainUnresolved(string expression)
	{
		string markedExpression = expression.Replace("NumberTwo", "{|#0:NumberTwo|}", StringComparison.Ordinal)
			.Replace(".Other", ".{|#1:Other|}", StringComparison.Ordinal);
		string source = $$"""
			using DimensionalQuantities.TypeSystem;
			namespace Other
			{
				public struct Power<T>
				{
					public static object Of(object value) => value;
				}
			}
			class Consumer
			{
				object Value(Length value) => {{markedExpression}};
			}
			""";
		QuantityGeneratorTest test = new()
		{
			TestBehaviors = TestBehaviors.SkipGeneratedSourcesCheck
		};
		test.TestState.Sources.Add(("Consumer.cs", source));
		test.ExpectedDiagnostics.Add(DiagnosticResult.CompilerError("CS0246").WithLocation(0));
		if (expression == "Power<NumberTwo>.Other(value)")
		{
			test.ExpectedDiagnostics.Add(DiagnosticResult.CompilerError("CS0117").WithLocation(1));
		}
		await test.RunAsync(TestContext.Current!.Execution.CancellationToken);
		Compilation output = test.Compilation;
		string[] aliases = output.SyntaxTrees.SelectMany(tree => tree.GetCompilationUnitRoot(TestContext.Current!.Execution.CancellationToken).Usings)
			.Where(directive => directive.Alias is not null).Select(directive => directive.Alias!.Name.Identifier.ValueText).ToArray();

		using (Assert.Multiple())
		{
			await Assert.That(aliases).DoesNotContain("NumberTwo");
			await Assert.That(output.GetDiagnostics(TestContext.Current!.Execution.CancellationToken).Any(diagnostic => diagnostic.Id == "CS0246" && diagnostic.GetMessage().Contains("NumberTwo", StringComparison.Ordinal))).IsTrue();
		}
	}

	[Test]
	public async Task RemovingEnglishPowerCallsRemovesTheirAliases()
	{
		const string source = """
			using DimensionalQuantities.TypeSystem;
			class Consumer
			{
				object Value(Length value) => Power<NumberTwo>.Of(value);
			}
			""";
		CSharpCompilation input = CreateInputCompilation(source);
		GeneratorDriver driver = CSharpGeneratorDriver.Create([new QuantityGenerator().AsSourceGenerator()], parseOptions: _parseOptions);
		driver = driver.RunGeneratorsAndUpdateCompilation(input, out Compilation original, out _, TestContext.Current!.Execution.CancellationToken);
		CSharpCompilation emptyInput = input.RemoveAllSyntaxTrees();
		driver.RunGeneratorsAndUpdateCompilation(emptyInput, out Compilation removed, out ImmutableArray<Diagnostic> diagnostics, TestContext.Current!.Execution.CancellationToken);
		string[] originalNames = original.SyntaxTrees.SelectMany(tree => tree.GetCompilationUnitRoot(TestContext.Current!.Execution.CancellationToken).Usings)
			.Where(directive => directive.Alias is not null).Select(directive => directive.Alias!.Name.Identifier.ValueText).ToArray();
		string[] remainingNames = removed.SyntaxTrees.SelectMany(tree => tree.GetCompilationUnitRoot(TestContext.Current!.Execution.CancellationToken).Usings)
			.Where(directive => directive.Alias is not null).Select(directive => directive.Alias!.Name.Identifier.ValueText).ToArray();

		using (Assert.Multiple())
		{
			await Assert.That(originalNames).Contains("NumberTwo");
			await Assert.That(remainingNames).DoesNotContain("NumberTwo");
			await Assert.That(diagnostics).IsEmpty();
			await Assert.That(removed.GetDiagnostics(TestContext.Current!.Execution.CancellationToken).Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)).IsEmpty();
		}
	}

	[Test]
	public async Task EnglishPowersWorkWithNestedCallsArithmeticAndLocals()
	{
		const string source = """
			using DimensionalQuantities.TypeSystem;
			public static class Consumer
			{
				public static double Value()
				{
					var squared = Power<NumberTwo>.Of(Current.FromAmps(3));
					var root = Power<NumberHalf>.Of(squared);
					Voltage voltage = root * Resistance.FromSiBaseUnit(4);
					Current nested = Power<NumberHalf>.Of(Power<NumberTwo>.Of(root));
					return voltage.AsSiBaseUnit() + nested.AsAmps();
				}
			}
			""";
		double result = await EvaluateSource<double>(source);

		await Assert.That(result).IsEqualTo(15);
	}

	[Test]
	public async Task EnglishLookingUserAliasKeepsItsDeclaredExponent()
	{
		const string source = """
			using DimensionalQuantities.TypeSystem;
			using NumberTwo = DimensionalQuantities.TypeSystem.TerminalHex3;
			public static class Consumer
			{
				public static double Value() => Power<NumberTwo>.Of(Length.FromMetres(3)).AsSiBaseUnit();
			}
			""";
		double result = await EvaluateSource<double>(source);

		await Assert.That(result).IsEqualTo(27);
	}

	[Test]
	public async Task ExplicitAliasInAnotherFileReservesTheName()
	{
		const string generatedAliasSource = """
			using DimensionalQuantities.TypeSystem;
			class First
			{
				public Area Value(Length value) => {|#1:Power<{|#0:NumberTwo|}>|}.Of(value);
			}
			""";
		const string explicitAliasSource = """
			using DimensionalQuantities.TypeSystem;
			using NumberTwo = DimensionalQuantities.TypeSystem.TerminalHex3;
			class Second
			{
				public Volume Value(Length value) => Power<NumberTwo>.Of(value);
			}
			""";
		QuantityGeneratorTest test = new()
		{
			TestBehaviors = TestBehaviors.SkipGeneratedSourcesCheck
		};
		test.TestState.Sources.Add(("Consumer.cs", generatedAliasSource));
		test.TestState.Sources.Add(("Second.cs", explicitAliasSource));
		test.ExpectedDiagnostics.Add(DiagnosticResult.CompilerError("CS0246").WithLocation(0));
		test.ExpectedDiagnostics.Add(DiagnosticResult.CompilerError("CS1929").WithLocation(1));
		await test.RunAsync(TestContext.Current!.Execution.CancellationToken);
		Compilation output = test.Compilation;
		Diagnostic[] errors = output.GetDiagnostics(TestContext.Current!.Execution.CancellationToken).Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).ToArray();

		using (Assert.Multiple())
		{
			await Assert.That(errors.Any(diagnostic => diagnostic.Id == "CS0246" && diagnostic.GetMessage().Contains("NumberTwo", StringComparison.Ordinal))).IsTrue();
			await Assert.That(errors.Any(diagnostic => diagnostic.Location.SourceTree?.FilePath == "Second.cs")).IsFalse();
			await Assert.That(output.SyntaxTrees.SelectMany(tree => tree.GetCompilationUnitRoot(TestContext.Current!.Execution.CancellationToken).Usings).Any(directive => directive.Alias?.Name.Identifier.ValueText == "NumberTwo" && directive.GlobalKeyword.IsKind(SyntaxKind.GlobalKeyword))).IsFalse();
		}
	}

	[Test]
	public async Task EquivalentEnglishNamesShareTheEncodedTypeAndPowerOverload()
	{
		const string source = """
			using DimensionalQuantities.TypeSystem;
			public static class Consumer
			{
				public static bool Value()
				{
					Length first = Power<NumberHalf>.Of(Area.FromSiBaseUnit(9));
					Length second = Power<NumberTwoQuarters>.Of(Area.FromSiBaseUnit(9));
					Length third = Power<Fraction<TerminalHex1, TerminalHex2>>.Of(Area.FromSiBaseUnit(9));
					return first == second && second == third && typeof(NumberHalf) == typeof(NumberTwoQuarters)
						&& typeof(NumberHalf) == typeof(Fraction<TerminalHex1, TerminalHex2>);
				}
			}
			""";

		await Assert.That(await EvaluateSource<bool>(source)).IsTrue();
	}

	[Test]
	public async Task EnglishZerothPowerReturnsDouble()
	{
		const string source = """
			using DimensionalQuantities.TypeSystem;
			public static class Consumer
			{
				public static double Value() => Power<NumberZero>.Of(Length.FromMetres(3));
			}
			""";

		await Assert.That(await EvaluateSource<double>(source)).IsEqualTo(1);
	}

	[Test]
	public async Task PowersReturnExistingQuantityTypesWhenCalledThroughAliases()
	{
		const string source = """
			using DimensionalQuantities.TypeSystem;
			using Two = DimensionalQuantities.TypeSystem.TerminalHex2;
			using Half = DimensionalQuantities.TypeSystem.Fraction<DimensionalQuantities.TypeSystem.TerminalHex1, DimensionalQuantities.TypeSystem.TerminalHex2>;
			using Squaring = DimensionalQuantities.TypeSystem.Power<DimensionalQuantities.TypeSystem.TerminalHex2>;
			public static class Consumer
			{
				public static double Value()
				{
					Length length = Length.FromMetres(3);
					Area first = Power<Two>.Of(length);
					Area second = Squaring.Of(length);
					Length root = Power<Half>.Of(first);
					Length equivalent = Power<Fraction<TerminalHex2, TerminalHex4>>.Of(second);
					Volume volume = Power<TerminalHex3>.Of(length);
					return first.AsSiBaseUnit() + second.AsSiBaseUnit() + root.AsSiBaseUnit() + equivalent.AsSiBaseUnit() + volume.AsSiBaseUnit();
				}
			}
			""";
		double result = await EvaluateSource<double>(source);
		double expected = 51;

		await Assert.That(result).IsEqualTo(expected);
	}

	[Test]
	[Arguments("var squared = Power<TerminalHex2>.Of(current); var result = squared * resistance;", "((Power)result).AsSiBaseUnit()", 36)]
	[Arguments("var squared = current * current; var result = Power<Fraction<TerminalHex1, TerminalHex2>>.Of(squared);", "((Current)result).AsAmps()", 3)]
	[Arguments("var squared = Power<TerminalHex2>.Of(current); var copy = squared; var result = Power<Fraction<TerminalHex1, TerminalHex2>>.Of(copy);", "((Current)result).AsAmps()", 3)]
	[Arguments("var result = Power<TerminalHex2>.Of(current * resistance);", "result.AsSiBaseUnit()", 144)]
	[Arguments("var result = Power<Fraction<TerminalHex1, TerminalHex2>>.Of(Power<TerminalHex2>.Of(current));", "((Current)result).AsAmps()", 3)]
	[Arguments("var identity = Power<TerminalHex0>.Of(current); var result = identity * current * resistance;", "((Voltage)result).AsSiBaseUnit()", 12)]
	public async Task PowersWorkWithArithmeticAndLocalVariables(string declarations, string expression, double expected)
	{
		string source = $$"""
			using DimensionalQuantities.TypeSystem;
			public static class Consumer
			{
				public static double Value()
				{
					Current current = Current.FromAmps(3);
					Resistance resistance = Resistance.FromSiBaseUnit(4);
					{{declarations}}
					return {{expression}};
				}
			}
			""";
		double result = await EvaluateSource<double>(source);

		await Assert.That(Math.Round(result, 12)).IsEqualTo(Math.Round(expected, 12));
	}

	[Test]
	public async Task ZerothPowerReturnsDouble()
	{
		const string source = """
			using DimensionalQuantities.TypeSystem;
			public static class Consumer
			{
				public static double Value() => Power<TerminalHex0>.Of(Length.FromMetres(3));
			}
			""";
		double result = await EvaluateSource<double>(source);

		await Assert.That(result).IsEqualTo(1);
	}

	[Test]
	[Arguments("Two")]
	[Arguments("NumberNotANumber", "DQ0007")]
	public async Task UnsupportedExponentNamesRemainCompilerErrors(string name, params string[] expectedDiagnosticIds)
	{
		string source = $$"""
			using DimensionalQuantities.TypeSystem;
			public static class Consumer
			{
				public static object Value(Length length) => {|#1:Power<{|#0:{{name}}|}>|}.Of(length);
			}
			""";
		QuantityGeneratorTest test = new()
		{
			TestBehaviors = TestBehaviors.SkipGeneratedSourcesCheck
		};
		test.TestState.Sources.Add(("Consumer.cs", source));
		foreach (string diagnosticId in expectedDiagnosticIds)
		{
			test.ExpectedDiagnostics.Add(new DiagnosticResult(diagnosticId, DiagnosticSeverity.Error)
				.WithLocation(0).WithMessage($"English exponent '{name}' cannot be resolved"));
		}
		test.ExpectedDiagnostics.Add(DiagnosticResult.CompilerError("CS0246").WithLocation(0));
		test.ExpectedDiagnostics.Add(DiagnosticResult.CompilerError("CS1929").WithLocation(1));
		await test.RunAsync(TestContext.Current!.Execution.CancellationToken);

		await Assert.That(test.Compilation.GetDiagnostics(TestContext.Current!.Execution.CancellationToken).Any(diagnostic => diagnostic.Id == "CS0246" && diagnostic.GetMessage().Contains(name, StringComparison.Ordinal))).IsTrue();
	}

	[Test]
	[Arguments("TerminalHex2", "TerminalHex3")]
	[Arguments("NumberTwo", "NumberThree")]
	public async Task EditingAndRemovingPowerCallsRemovesObsoleteGeneratedTypes(string originalExponent, string editedExponent)
	{
		string source = $$"""
			using DimensionalQuantities.TypeSystem;
			public static class Consumer
			{
				public static object Value(Current current) => Power<{{originalExponent}}>.Of(current * Length.FromMetres(1));
			}
			""";
		CSharpCompilation input = CreateInputCompilation(source);
		SyntaxTree originalTree = input.SyntaxTrees.Single();
		SyntaxTree editedTree = CSharpSyntaxTree.ParseText(source.Replace(originalExponent, editedExponent, StringComparison.Ordinal), _parseOptions, path: "Consumer.cs", cancellationToken: TestContext.Current!.Execution.CancellationToken);
		GeneratorDriver driver = CSharpGeneratorDriver.Create([new QuantityGenerator().AsSourceGenerator()], parseOptions: _parseOptions);
		driver = driver.RunGeneratorsAndUpdateCompilation(input, out Compilation originalOutput, out ImmutableArray<Diagnostic> originalDiagnostics, TestContext.Current!.Execution.CancellationToken);

		using (Assert.Multiple())
		{
			await Assert.That(originalDiagnostics).IsEmpty();
			await Assert.That(originalOutput.GetDiagnostics(TestContext.Current!.Execution.CancellationToken).Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)).IsEmpty();
			await Assert.That(originalOutput.GetTypeByMetadataName("DimensionalQuantities.Generated.LengthSquaredCurrentSquaredExtensions")).IsNotNull();
		}

		CSharpCompilation editedInput = input.ReplaceSyntaxTree(originalTree, editedTree);
		driver = driver.RunGeneratorsAndUpdateCompilation(editedInput, out Compilation editedOutput, out ImmutableArray<Diagnostic> editedDiagnostics, TestContext.Current!.Execution.CancellationToken);
		using (Assert.Multiple())
		{
			await Assert.That(editedDiagnostics).IsEmpty();
			await Assert.That(editedOutput.GetDiagnostics(TestContext.Current!.Execution.CancellationToken).Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)).IsEmpty();
			await Assert.That(editedOutput.GetTypeByMetadataName("DimensionalQuantities.Generated.LengthSquaredCurrentSquaredExtensions")).IsNull();
			await Assert.That(editedOutput.GetTypeByMetadataName("DimensionalQuantities.Generated.LengthCubedCurrentCubedExtensions")).IsNotNull();
		}

		CSharpCompilation emptyInput = editedInput.RemoveSyntaxTrees(editedTree);
		driver.RunGeneratorsAndUpdateCompilation(emptyInput, out Compilation emptyOutput, out ImmutableArray<Diagnostic> emptyDiagnostics, TestContext.Current!.Execution.CancellationToken);
		using (Assert.Multiple())
		{
			await Assert.That(emptyDiagnostics).IsEmpty();
			await Assert.That(emptyOutput.GetDiagnostics(TestContext.Current!.Execution.CancellationToken).Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)).IsEmpty();
			await Assert.That(emptyOutput.GetTypeByMetadataName("DimensionalQuantities.Generated.LengthCubedCurrentCubedExtensions")).IsNull();
		}
	}

	[Test]
	[Arguments("Squared", 3, 9)]
	[Arguments("Cubed", 3, 27)]
	[Arguments("Pow4", 2, 16)]
	[Arguments("Pow5", 2, 32)]
	[Arguments("Pow6", 2, 64)]
	[Arguments("SquareRoot", 9, 3)]
	[Arguments("CubeRoot", 27, 3)]
	[Arguments("Root4", 16, 2)]
	[Arguments("Root5", 32, 2)]
	[Arguments("Root6", 64, 2)]
	public async Task ConveniencePowersCompileAndExecute(string method, double value, double expected)
	{
		string source = $$"""
			public static class Consumer
			{
				public static double Value() => Length.FromMetres({{value.ToString(System.Globalization.CultureInfo.InvariantCulture)}}).{{method}}().AsSiBaseUnit();
			}
			""";
		double result = await EvaluateSource<double>(source);

		await Assert.That(Math.Round(result, 12)).IsEqualTo(Math.Round(expected, 12));
	}

	[Test]
	public async Task ConveniencePowersShareQuantityTypesWithGenericPowersAndArithmetic()
	{
		const string source = """
			using DimensionalQuantities.TypeSystem;
			public static class Consumer
			{
				public static double Value()
				{
					Length length = Length.FromMetres(3);
					Area area = length.Squared();
					Volume volume = length.Cubed();
					Length root = area.SquareRoot();
					Length cubeRoot = volume.CubeRoot();
					var fourthPower = length.Pow4();
					Length fourthRoot = fourthPower.Root4();
					Area fromGeneric = Power<NumberTwo>.Of(root);
					Area fromProduct = root * cubeRoot;
					return area.AsSiBaseUnit() + volume.AsSiBaseUnit() + fourthRoot.AsMetres()
						+ fromGeneric.AsSiBaseUnit() + fromProduct.AsSiBaseUnit();
				}
			}
			""";
		double result = await EvaluateSource<double>(source);

		await Assert.That(Math.Round(result, 12)).IsEqualTo(Math.Round(57d, 12));
	}

	[Test]
	[Arguments("current.Squared().SquareRoot() * resistance", 12)]
	[Arguments("Power<NumberHalf>.Of(current.Squared()) * resistance", 12)]
	[Arguments("Power<NumberTwo>.Of(current).SquareRoot() * resistance", 12)]
	[Arguments("(current * resistance).Squared().SquareRoot()", 12)]
	public async Task ConveniencePowersWorkInsideNestedExpressions(string expression, double expected)
	{
		string source = $$"""
			using DimensionalQuantities.TypeSystem;
			public static class Consumer
			{
				public static double Value()
				{
					Current current = Current.FromAmps(3);
					Resistance resistance = Resistance.FromSiBaseUnit(4);
					Voltage voltage = {{expression}};
					return voltage.AsSiBaseUnit();
				}
			}
			""";
		double result = await EvaluateSource<double>(source);

		await Assert.That(Math.Round(result, 12)).IsEqualTo(Math.Round(expected, 12));
	}

	[Test]
	public async Task GeneratesOnlyTheRequestedIntermediateConvenienceOverloadOnce()
	{
		const string source = """
			class Consumer
			{
				object First(Length length, Current current) => (length * current).Squared();
				object Second(Length length, Current current) => (length * current).Squared();
			}
			""";
		CSharpCompilation output = await Compile(source);
		string[] convenienceNames = ["Squared", "Cubed", "Pow4", "Pow5", "Pow6", "SquareRoot", "CubeRoot", "Root4", "Root5", "Root6"];
		string[] result = ReadConvenienceMethods(output, new(Length: 1, ElectricCurrent: 1)).Where(convenienceNames.Contains).ToArray();
		string[] expected = ["Squared"];

		await Assert.That(result).IsEquivalentTo(expected, TUnit.Assertions.Enums.CollectionOrdering.Matching);
	}

	[Test]
	public async Task BaseAndCatalogueHelpersAreAvailableWithoutConsumerCode()
	{
		CSharpCompilation result = await Compile(string.Empty);
		string[] expected = ["Squared", "Cubed", "Pow4", "Pow5", "Pow6", "SquareRoot", "CubeRoot", "Root4", "Root5", "Root6"];
		Dimension[] dimensions = QuantityDiscovery.Discover([]).KnownQuantities.Select(quantity => quantity.Dimension).ToArray();

		foreach (Dimension dimension in dimensions)
		{
			await Assert.That(ReadConvenienceMethods(result, dimension).Where(expected.Contains).Order()).IsEquivalentTo(expected.Order(), TUnit.Assertions.Enums.CollectionOrdering.Matching);
		}
	}

	[Test]
	public async Task InferredCatalogueQuantityReusesItsDefaultConvenienceMethod()
	{
		const string source = """
			public static class Consumer
			{
				public static double Value()
				{
					Length length = Length.FromMetres(3);
					var area = length * length;
					return area.Squared().AsSiBaseUnit();
				}
			}
			""";
		double result = await EvaluateSource<double>(source);

		await Assert.That(result).IsEqualTo(81);
	}

	[Test]
	public async Task CatalogueConvenienceMethodsAreBoundBeforeDemandGeneration()
	{
		const string source = """
			public static class Consumer
			{
				public static object Value(Voltage voltage) => voltage.Squared();
			}
			""";
		SemanticProbeTest test = new()
		{
			TestBehaviors = TestBehaviors.SkipGeneratedSourcesCheck
		};
		test.TestState.Sources.Add(("Consumer.cs", source));
		await test.RunAsync(TestContext.Current!.Execution.CancellationToken);
		Compilation result = test.Compilation;
		INamedTypeSymbol probe = result.GetTypeByMetadataName("SemanticProbe")!;
		IFieldSymbol resolved = (await Assert.That(await Assert.That(probe.GetMembers("FactoryResolved")).HasSingleItem()).IsAssignableTo<IFieldSymbol>())!;

		await Assert.That(resolved.ConstantValue is true).IsTrue();
	}

	[Test]
	public async Task ExistingQuantityExtensionMethodKeepsItsBehaviour()
	{
		const string source = """
			public static class UserMethods
			{
				public static double Squared(this Length value) => 42;
			}
			public static class Consumer
			{
				public static double Value() => Length.FromMetres(3).Squared();
			}
			""";
		double result = await EvaluateSource<double>(source);

		await Assert.That(result).IsEqualTo(42);
	}

	[Test]
	public async Task ConvenienceMethodCoexistsWithAnExistingOverload()
	{
		const string source = """
			public static class UserMethods
			{
				public static double Squared(this Length value, int factor) => value.AsMetres() * factor;
			}
			public static class Consumer
			{
				public static double[] Value()
				{
					Length length = Length.FromMetres(3);
					return [length.Squared().AsSiBaseUnit(), length.Squared(4)];
				}
			}
			""";
		double[] result = await EvaluateSource<double[]>(source);
		double[] expected = [9, 12];

		await Assert.That(result).IsEquivalentTo(expected, TUnit.Assertions.Enums.CollectionOrdering.Matching);
	}

	[Test]
	[Arguments("(3d).Squared()", "CS1929")]
	[Arguments("Length.FromMetres(3).Pow7()", "CS1061")]
	public async Task UnsupportedConvenienceCallsRemainCompilerErrors(string expression, string diagnosticId)
	{
		string markedExpression = expression == "(3d).Squared()"
			? "({|#0:3d|}).Squared()"
			: "Length.FromMetres(3).{|#0:Pow7|}()";
		string source = $$"""
			class Consumer
			{
				object Value() => {{markedExpression}};
			}
			""";
		QuantityGeneratorTest test = new()
		{
			TestBehaviors = TestBehaviors.SkipGeneratedSourcesCheck
		};
		test.TestState.Sources.Add(("Consumer.cs", source));
		test.ExpectedDiagnostics.Add(DiagnosticResult.CompilerError(diagnosticId).WithLocation(0));
		await test.RunAsync(TestContext.Current!.Execution.CancellationToken);

		await Assert.That(test.Compilation.GetDiagnostics(TestContext.Current!.Execution.CancellationToken).Any(diagnostic => diagnostic.Id == diagnosticId)).IsTrue();
	}

	[Test]
	public async Task RemovingIntermediateConvenienceCallsRemovesTheirGeneratedMethods()
	{
		const string source = """
			class Consumer
			{
				object Value(Length length, Current current) => (length * current).Squared();
			}
			""";
		CSharpCompilation input = CreateInputCompilation(source);
		GeneratorDriver driver = CSharpGeneratorDriver.Create([new QuantityGenerator().AsSourceGenerator()], parseOptions: _parseOptions);
		driver = driver.RunGeneratorsAndUpdateCompilation(input, out Compilation original, out _, TestContext.Current!.Execution.CancellationToken);
		driver.RunGeneratorsAndUpdateCompilation(input.RemoveAllSyntaxTrees(), out Compilation removed, out ImmutableArray<Diagnostic> diagnostics, TestContext.Current!.Execution.CancellationToken);
		string[] originalMethods = ReadConvenienceMethods(original, new(Length: 1, ElectricCurrent: 1));
		string[] remainingMethods = ReadConvenienceMethods(removed, new(Length: 1, ElectricCurrent: 1));

		using (Assert.Multiple())
		{
			await Assert.That(originalMethods).Contains("Squared");
			await Assert.That(remainingMethods).DoesNotContain("Squared");
			await Assert.That(diagnostics).IsEmpty();
		}
	}


	[Test]
	public async Task EditingExplicitLocalUpdatesItsDependentArithmetic()
	{
		const string source = """
			class Consumer
			{
				object Value(Length length, Current current, Time time)
				{
					LengthCurrent value = length * current;
					return value * time;
				}
			}
			""";
		string edited = source.Replace("LengthCurrent value = length * current", "LengthTime value = length * time", StringComparison.Ordinal);
		CSharpCompilation input = CreateInputCompilation(source);
		GeneratorDriver driver = CSharpGeneratorDriver.Create([new QuantityGenerator().AsSourceGenerator()], parseOptions: _parseOptions);
		driver = driver.RunGeneratorsAndUpdateCompilation(input, out _, out _, TestContext.Current!.Execution.CancellationToken);
		CSharpCompilation changed = input.ReplaceSyntaxTree(input.SyntaxTrees.Single(), CSharpSyntaxTree.ParseText(edited, _parseOptions, path: "Consumer.cs", cancellationToken: TestContext.Current!.Execution.CancellationToken));
		driver.RunGeneratorsAndUpdateCompilation(changed, out Compilation result, out ImmutableArray<Diagnostic> diagnostics, TestContext.Current!.Execution.CancellationToken);

		using (Assert.Multiple())
		{
			await Assert.That(diagnostics).IsEmpty();
			await Assert.That(result.GetDiagnostics(TestContext.Current!.Execution.CancellationToken).Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)).IsEmpty();
			await Assert.That(result.GetTypeByMetadataName("DimensionalQuantities.Generated.LengthCurrentExtensions")).IsNull();
			await Assert.That(result.GetTypeByMetadataName("DimensionalQuantities.Generated.LengthTimeCurrentExtensions")).IsNull();
			await Assert.That(result.GetTypeByMetadataName("DimensionalQuantities.Generated.LengthTimeSquaredExtensions")).IsNotNull();
		}
	}


	[Test]
	public async Task EditingConditionalBranchesRemovesObsoleteDependentOperations()
	{
		const string source = """
			class Consumer
			{
				object Value(bool choose, Length length, Current current, Time time)
				{
					var product = choose ? length * current : length * current;
					return product * time;
				}
			}
			""";
		string edited = source.Replace("length * current", "length * time", StringComparison.Ordinal);
		CSharpCompilation input = CreateInputCompilation(source);
		GeneratorDriver driver = CSharpGeneratorDriver.Create([new QuantityGenerator().AsSourceGenerator()], parseOptions: _parseOptions);
		driver = driver.RunGeneratorsAndUpdateCompilation(input, out _, out _, TestContext.Current!.Execution.CancellationToken);
		SyntaxTree replacement = CSharpSyntaxTree.ParseText(edited, _parseOptions, path: "Consumer.cs", cancellationToken: TestContext.Current!.Execution.CancellationToken);
		driver.RunGeneratorsAndUpdateCompilation(input.ReplaceSyntaxTree(input.SyntaxTrees.Single(), replacement), out Compilation result, out ImmutableArray<Diagnostic> diagnostics, TestContext.Current!.Execution.CancellationToken);

		using (Assert.Multiple())
		{
			await Assert.That(diagnostics).IsEmpty();
			await Assert.That(result.GetDiagnostics(TestContext.Current!.Execution.CancellationToken).Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)).IsEmpty();
			await Assert.That(result.GetTypeByMetadataName("DimensionalQuantities.Generated.LengthTimeCurrentExtensions")).IsNull();
			await Assert.That(result.GetTypeByMetadataName("DimensionalQuantities.Generated.LengthTimeSquaredExtensions")).IsNotNull();
		}
	}


	[Test]
	public async Task EditingMemberDefinitionRemovesObsoleteDependentOperations()
	{
		const string source = """
			class Inputs
			{
				public static LengthCurrent Stored => Length.FromMetres(2) * Current.FromAmps(3);
			}
			""";
		const string consumer = """
			class Consumer
			{
				object Value(Time time) => Inputs.Stored * time;
			}
			""";
		string edited = source.Replace("LengthCurrent", "LengthTime", StringComparison.Ordinal).Replace("Current.FromAmps", "Time.FromSeconds", StringComparison.Ordinal);
		SyntaxTree memberTree = CSharpSyntaxTree.ParseText(source, _parseOptions, path: "Inputs.cs", cancellationToken: TestContext.Current!.Execution.CancellationToken);
		CSharpCompilation input = CreateInputCompilation(consumer).AddSyntaxTrees(memberTree);
		GeneratorDriver driver = CSharpGeneratorDriver.Create([new QuantityGenerator().AsSourceGenerator()], parseOptions: _parseOptions);
		driver = driver.RunGeneratorsAndUpdateCompilation(input, out _, out _, TestContext.Current!.Execution.CancellationToken);
		SyntaxTree replacement = CSharpSyntaxTree.ParseText(edited, _parseOptions, path: "Inputs.cs", cancellationToken: TestContext.Current!.Execution.CancellationToken);
		driver.RunGeneratorsAndUpdateCompilation(input.ReplaceSyntaxTree(memberTree, replacement), out Compilation result, out ImmutableArray<Diagnostic> diagnostics, TestContext.Current!.Execution.CancellationToken);

		using (Assert.Multiple())
		{
			await Assert.That(diagnostics).IsEmpty();
			await Assert.That(result.GetDiagnostics(TestContext.Current!.Execution.CancellationToken).Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)).IsEmpty();
			await Assert.That(result.GetTypeByMetadataName("DimensionalQuantities.Generated.LengthTimeCurrentExtensions")).IsNull();
			await Assert.That(result.GetTypeByMetadataName("DimensionalQuantities.Generated.LengthTimeSquaredExtensions")).IsNotNull();
		}
	}


	[Test]
	public async Task EditingMethodDefinitionRefreshesUnchangedConsumers()
	{
		const string source = """
			class Inputs
			{
				public static LengthCurrent Make() => Length.FromMetres(2) * Current.FromAmps(3);
			}
			""";
		const string consumer = """
			class Consumer
			{
				object Value(Time time) => Inputs.Make() * time;
			}
			""";
		string edited = source.Replace("LengthCurrent", "LengthTime", StringComparison.Ordinal).Replace("Current.FromAmps", "Time.FromSeconds", StringComparison.Ordinal);
		SyntaxTree memberTree = CSharpSyntaxTree.ParseText(source, _parseOptions, path: "Inputs.cs", cancellationToken: TestContext.Current!.Execution.CancellationToken);
		CSharpCompilation input = CreateInputCompilation(consumer).AddSyntaxTrees(memberTree);
		GeneratorDriver driver = CSharpGeneratorDriver.Create([new QuantityGenerator().AsSourceGenerator()], parseOptions: _parseOptions);
		driver = driver.RunGeneratorsAndUpdateCompilation(input, out _, out _, TestContext.Current!.Execution.CancellationToken);
		SyntaxTree replacement = CSharpSyntaxTree.ParseText(edited, _parseOptions, path: "Inputs.cs", cancellationToken: TestContext.Current!.Execution.CancellationToken);
		driver.RunGeneratorsAndUpdateCompilation(input.ReplaceSyntaxTree(memberTree, replacement), out Compilation result, out ImmutableArray<Diagnostic> diagnostics, TestContext.Current!.Execution.CancellationToken);

		using (Assert.Multiple())
		{
			await Assert.That(diagnostics).IsEmpty();
			await Assert.That(result.GetDiagnostics(TestContext.Current!.Execution.CancellationToken).Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)).IsEmpty();
			await Assert.That(result.GetTypeByMetadataName("DimensionalQuantities.Generated.LengthTimeCurrentExtensions")).IsNull();
			await Assert.That(result.GetTypeByMetadataName("DimensionalQuantities.Generated.LengthTimeSquaredExtensions")).IsNotNull();
		}
	}

	[Test]
	[Arguments(false, 216)]
	[Arguments(true, 72)]
	public async Task WindingLossHelpersPreserveUnitsAndRoundTripResistance(bool delta, double expectedLoss)
	{
		string source = $$"""
			public static class Consumer
			{
				private static Current PhaseCurrent(Current line, bool delta) => delta ? line / System.Math.Sqrt(3) : line;
				private static Power Loss(Resistance resistance, Current line, bool delta)
				{
					Current phase = PhaseCurrent(line, delta);
					CurrentSquared squared = phase.Squared();
					return 3 * squared * resistance;
				}
				private static Resistance Recover(Power loss, Current line, bool delta)
				{
					Current phase = PhaseCurrent(line, delta);
					CurrentSquared denominator = 3 * phase.Squared();
					return loss / denominator;
				}
				public static double[] Value()
				{
					Current line = Current.FromAmps(12);
					Resistance resistance = Resistance.FromSiBaseUnit(0.5);
					Power loss = Loss(resistance, line, {{delta.ToString().ToLowerInvariant()}});
					Resistance recovered = Recover(loss, line, {{delta.ToString().ToLowerInvariant()}});
					return [loss.AsSiBaseUnit(), recovered.AsSiBaseUnit()];
				}
			}
			""";
		double[] result = await EvaluateSource<double[]>(source);

		using (Assert.Multiple())
		{
			await Assert.That(Math.Round(result[0], 12)).IsEqualTo(Math.Round(expectedLoss, 12));
			await Assert.That(Math.Round(result[1], 12)).IsEqualTo(Math.Round(0.5, 12));
		}
	}


	[Test]
	public async Task TypeOnlyDeclarationsGenerateQuantitiesInPublicApisAndCollections()
	{
		const string source = """
			public record Measurement(LengthCurrent Value);
			public class Consumer
			{
				public LengthCurrent Field;
				public LengthCurrent Property { get; set; }
				public System.Collections.Generic.List<LengthCurrent> Values { get; } = new();
				public LengthCurrent[] Copy(LengthCurrent[] values) => values;
				public LengthCurrent Identity(LengthCurrent value) => value;
			}
			""";
		CSharpCompilation result = await Compile(source);

		await Assert.That(result.GetTypeByMetadataName("DimensionalQuantities.Generated.LengthCurrentExtensions")).IsNotNull();
	}

	[Test]
	public async Task TypeOnlyParameterSuppliesDimensionsToArithmeticWithoutAnInitialiser()
	{
		const string source = """
			public static class Consumer
			{
				private static LengthTimeCurrent Multiply(LengthCurrent input, Time time) => input * time;
				public static double Value() => Multiply(LengthCurrent.FromSiBaseUnit(6), Time.FromSeconds(4)).AsSiBaseUnit();
			}
			""";
		double result = await EvaluateSource<double>(source);

		await Assert.That(result).IsEqualTo(24);
	}


	[Test]
	[Arguments("""
		public class LengthCurrent
		{
		}
		""")]
	[Arguments("""
		using LengthCurrent = System.Int32;
		""")]
	public async Task ExistingTypesAndAliasesAreNotReplacedByQuantityNames(string declaration)
	{
		string source = $$"""
			{{declaration}}
			class Consumer
			{
				object Value(LengthCurrent value) => value;
			}
			""";
		CSharpCompilation result = await Compile(source);

		await Assert.That(result.GetTypeByMetadataName("DimensionalQuantities.Generated.LengthCurrentExtensions")).IsNull();
	}

	[Test]
	public async Task QuantityLookingVariableNamesDoNotRequestTypes()
	{
		const string source = """
			class Consumer
			{
				int Value()
				{
					int LengthCurrent = 7;
					return LengthCurrent;
				}
			}
			""";
		CSharpCompilation result = await Compile(source);

		await Assert.That(result.GetTypeByMetadataName("DimensionalQuantities.Generated.LengthCurrentExtensions")).IsNull();
	}

	[Test]
	public async Task TypeNameDiscoveryPreservesExplicitAliasesInOtherFiles()
	{
		const string source = """
			class First
			{
				public {|#0:LengthCurrent|} Value;
			}
			""";
		const string aliasSource = """
			using LengthCurrent = System.Int32;
			class Second
			{
				public int Value(LengthCurrent value) => value;
			}
			""";
		QuantityGeneratorTest test = new()
		{
			TestBehaviors = TestBehaviors.SkipGeneratedSourcesCheck
		};
		test.TestState.Sources.Add(("Consumer.cs", source));
		test.TestState.Sources.Add(("Alias.cs", aliasSource));
		test.ExpectedDiagnostics.Add(DiagnosticResult.CompilerError("CS0246").WithLocation(0));
		await test.RunAsync(TestContext.Current!.Execution.CancellationToken);
		Diagnostic[] errors = test.Compilation.GetDiagnostics(TestContext.Current!.Execution.CancellationToken).Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).ToArray();

		using (Assert.Multiple())
		{
			await Assert.That(errors.Any(error => error.Id == "CS0246" && error.Location.SourceTree?.FilePath == "Consumer.cs")).IsTrue();
			await Assert.That(errors.Any(error => error.Location.SourceTree?.FilePath == "Alias.cs")).IsFalse();
		}
	}

	[Test]
	public async Task RemovingTypeOnlyDeclarationsRemovesTheirQuantities()
	{
		const string source = """
			class Consumer
			{
				public LengthCurrent Identity(LengthCurrent value) => value;
			}
			""";
		CSharpCompilation input = CreateInputCompilation(source);
		GeneratorDriver driver = CSharpGeneratorDriver.Create([new QuantityGenerator().AsSourceGenerator()], parseOptions: _parseOptions);
		driver = driver.RunGeneratorsAndUpdateCompilation(input, out Compilation original, out _, TestContext.Current!.Execution.CancellationToken);
		driver.RunGeneratorsAndUpdateCompilation(input.RemoveAllSyntaxTrees(), out Compilation result, out ImmutableArray<Diagnostic> diagnostics, TestContext.Current!.Execution.CancellationToken);

		using (Assert.Multiple())
		{
			await Assert.That(original.GetTypeByMetadataName("DimensionalQuantities.Generated.LengthCurrentExtensions")).IsNotNull();
			await Assert.That(result.GetTypeByMetadataName("DimensionalQuantities.Generated.LengthCurrentExtensions")).IsNull();
			await Assert.That(diagnostics).IsEmpty();
		}
	}

	[Test]
	[Arguments("Library.Create()")]
	[Arguments("Library.Field")]
	[Arguments("Library.Property")]
	[Arguments("Library.Values()[0]")]
	[Arguments("Library.Measure().Value")]
	public async Task ReferencedQuantityValuesGetLocalConversionsWithoutArithmetic(string expression)
	{
		PortableExecutableReference library = await CreateLibraryReference("""
			public static class Library
			{
				public static LengthCurrent Create() => Length.FromMetres(2) * Current.FromAmps(3);
				public static LengthCurrent Field;
				public static LengthCurrent Property => Create();
				public static System.Collections.Generic.List<LengthCurrent> Values() => new() { Create() };
				public static Measurement Measure() => new();
			}
			public sealed class Measurement
			{
				public LengthCurrent Value => Library.Create();
			}
			""");
		CSharpCompilation result = await Compile($$"""
			public class Consumer
			{
				public double Value() => {{expression}}.AsPrefixedUnits(3, 0);
			}
			""", library);

		await Assert.That(result.Assembly.GetTypeByMetadataName("DimensionalQuantities.Generated.LengthCurrentExtensions")).IsNotNull();
	}

	[Test]
	public async Task ReferencedCollectionTypesRequestTheirNestedQuantity()
	{
		PortableExecutableReference library = await CreateLibraryReference("""
			public static class Library
			{
				public static System.Collections.Generic.List<LengthCurrent[]> Values() => new();
			}
			""");
		CSharpCompilation result = await Compile("""
			public class Consumer
			{
				public object Value() => Library.Values();
			}
			""", library);

		await Assert.That(result.Assembly.GetTypeByMetadataName("DimensionalQuantities.Generated.LengthCurrentExtensions")).IsNotNull();
	}

	[Test]
	public async Task RemovingMetadataUsageRemovesItsLocallyGeneratedConversions()
	{
		PortableExecutableReference library = await CreateLibraryReference("""
			public static class Library
			{
				public static LengthCurrent Create() => default;
			}
			""");
		CSharpCompilation input = CreateInputCompilation("""
			public class Consumer
			{
				public object Value() => Library.Create();
			}
			""").AddReferences(library);
		GeneratorDriver driver = CSharpGeneratorDriver.Create([new QuantityGenerator().AsSourceGenerator()], parseOptions: _parseOptions);
		driver = driver.RunGeneratorsAndUpdateCompilation(input, out Compilation original, out _, TestContext.Current!.Execution.CancellationToken);

		driver.RunGeneratorsAndUpdateCompilation(input.RemoveAllSyntaxTrees(), out Compilation result, out ImmutableArray<Diagnostic> diagnostics, TestContext.Current!.Execution.CancellationToken);

		using (Assert.Multiple())
		{
			await Assert.That(original.Assembly.GetTypeByMetadataName("DimensionalQuantities.Generated.LengthCurrentExtensions")).IsNotNull();
			await Assert.That(result.Assembly.GetTypeByMetadataName("DimensionalQuantities.Generated.LengthCurrentExtensions")).IsNull();
			await Assert.That(diagnostics).IsEmpty();
		}
	}

	[Test]
	public async Task ReferencedClassesWithQuantityNamesAreNotTreatedAsQuantities()
	{
		PortableExecutableReference library = await CreateLibraryReference("""
			public class LengthCurrent
			{
			}
			public static class Library
			{
				public static LengthCurrent Create() => new();
			}
			""");
		CSharpCompilation result = await Compile("""
			public class Consumer
			{
				public object Value() => Library.Create();
			}
			""", library);

		await Assert.That(result.Assembly.GetTypeByMetadataName("DimensionalQuantities.Generated.LengthCurrentExtensions")).IsNull();
	}

	[Test]
	public async Task MetadataDiscoveryPreservesExplicitConsumerAliases()
	{
		PortableExecutableReference library = await CreateLibraryReference("""
			public static class Library
			{
				public static LengthCurrent Create() => default;
			}
			""");
		await Compile("""
			using LengthCurrent = System.Int32;
			public class Consumer
			{
				public object Value() => Library.Create();
				public LengthCurrent Count => 1;
			}
			""", library);
	}

	[Test]
	[Arguments("""
		public class LengthCurrent
		{
			public int Marker
			{
				get;
				init;
			}
		}
		""", "LengthCurrent", "new() { Marker = 7 }")]
	[Arguments("""
		namespace LengthCurrent
		{
			public class Item
			{
			}
		}
		""", "LengthCurrent.Item", "new()")]
	public async Task MetadataDiscoveryPreservesExistingConsumerTypesAndNamespaces(string declaration, string type, string value)
	{
		PortableExecutableReference library = await CreateLibraryReference("""
			public static class Library
			{
				public static LengthCurrent Create() => default;
			}
			""");
		string source = $$"""
			{{declaration}}
			public class Consumer
			{
				public object Value() => Library.Create();
				public {{type}} Item => {{value}};
			}
			""";
		await Compile(source, library);
	}

	[Test]
	public async Task ReferencedGenericResultsGetConversionsAfterTheirArgumentsResolve()
	{
		PortableExecutableReference library = await CreateLibraryReference("""
			public static class Library
			{
				public static LengthTime Convert<T>(T value) => default;
			}
			""");
		const string source = """
			public static class Consumer
			{
				public static double Value(Length length, Current current) => Library.Convert(length * current).AsPrefixedUnits(0, 0);
			}
			""";
		CSharpCompilation result = await Compile(source, library);

		await Assert.That(result.Assembly.GetTypeByMetadataName("DimensionalQuantities.Generated.LengthTimeExtensions")).IsNotNull();
	}

	private static async Task<PortableExecutableReference> CreateLibraryReference(string source)
	{
		CSharpCompilation library = (await Compile(source)).WithAssemblyName("ReferencedQuantities");
		using MemoryStream stream = new();
		EmitResult emitted = library.Emit(stream, cancellationToken: TestContext.Current!.Execution.CancellationToken);
		if (!emitted.Success)
		{
			throw new InvalidOperationException(string.Join(Environment.NewLine, emitted.Diagnostics));
		}
		return MetadataReference.CreateFromImage(stream.ToArray());
	}

	private static string[] ReadConvenienceMethods(Compilation compilation, Dimension dimension)
	{
		QuantityTypeReader reader = new(compilation);
		return compilation.SyntaxTrees.SelectMany(tree => tree.GetRoot(TestContext.Current!.Execution.CancellationToken).DescendantNodes().OfType<ExtensionBlockDeclarationSyntax>())
			.Where(block => block.ParameterList is { Parameters.Count: 1 } parameters && parameters.Parameters[0].Type is { } type
				&& reader.TryRead(compilation.GetSemanticModel(block.SyntaxTree).GetTypeInfo(type).Type, out Dimension receiver, TestContext.Current!.Execution.CancellationToken)
				&& receiver == dimension)
			.SelectMany(block => block.Members.OfType<MethodDeclarationSyntax>())
			.Where(method => method.ParameterList.Parameters.Count == 0 && !method.Modifiers.Any(SyntaxKind.StaticKeyword))
			.Select(method => method.Identifier.ValueText).ToArray();
	}

	private static async Task<T> Evaluate<T>(string expression)
	{
		string source = $$"""
			public static class Consumer
			{
				public static global::{{typeof(T).FullName}} Value() => {{expression}};
			}
			""";
		return await EvaluateSource<T>(source);
	}

	private static async Task<T> EvaluateSource<T>(string source)
	{
		CSharpCompilation compilation = await Compile(source);
		return await EvaluateCompilation<T>(compilation);
	}

	private static async Task<T> EvaluateCompilation<T>(Compilation compilation)
	{
		using MemoryStream assemblyBytes = new();
		EmitResult emitResult = compilation.Emit(assemblyBytes, cancellationToken: TestContext.Current!.Execution.CancellationToken);
		if (!emitResult.Success)
		{
			throw new InvalidOperationException(string.Join(Environment.NewLine, emitResult.Diagnostics));
		}
		Assembly assembly = Assembly.Load(assemblyBytes.ToArray());
		MethodInfo method = assembly.GetType("Consumer")!.GetMethod("Value")!;
		object? value = method.Invoke(null, null);
		await Assert.That(value?.GetType()).IsEqualTo(typeof(T));
		return (T)value!;
	}

	private static async Task<CSharpCompilation> Compile(string source, params MetadataReference[] references)
	{
		QuantityGeneratorTest test = new()
		{
			// These tests inspect compilation or execution, rather than snapshotting the default catalogue.
			TestBehaviors = TestBehaviors.SkipGeneratedSourcesCheck
		};
		test.TestState.Sources.Add(("Consumer.cs", source));
		test.TestState.AdditionalReferences.AddRange(references);
		await test.RunAsync(TestContext.Current!.Execution.CancellationToken);
		return (CSharpCompilation)test.Compilation;
	}

	private static CSharpCompilation CreateInputCompilation(string source)
	{
		string[] platformAssemblies = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator);
		IEnumerable<PortableExecutableReference> references = platformAssemblies.Select(path => MetadataReference.CreateFromFile(path))
			.Append(MetadataReference.CreateFromFile(typeof(Quantity<>).Assembly.Location));
		return CSharpCompilation.Create(
			"GeneratedQuantityConsumer",
			[CSharpSyntaxTree.ParseText(source, _parseOptions, path: "Consumer.cs")],
			references,
			new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
	}

	private sealed class SemanticProbeTest : QuantityGeneratorTest
	{
		protected override IEnumerable<Type> GetSourceGenerators() =>
			base.GetSourceGenerators().Append(typeof(SemanticProbeGenerator));
	}

	private sealed class SemanticProbeGenerator : IIncrementalGenerator
	{
		public SemanticProbeGenerator()
		{
		}

		public void Initialize(IncrementalGeneratorInitializationContext context)
		{
			IncrementalValuesProvider<(bool IsInvocation, bool Resolved)> observed = context.SyntaxProvider.CreateSyntaxProvider(
				static (node, _) => node.SyntaxTree.FilePath == "Consumer.cs" && node is (ParameterSyntax or InvocationExpressionSyntax),
				static (syntaxContext, _) =>
				{
					bool isInvocation = syntaxContext.Node is InvocationExpressionSyntax;
					ITypeSymbol? type = syntaxContext.Node switch
					{
						ParameterSyntax parameter => (syntaxContext.SemanticModel.GetDeclaredSymbol(parameter) as IParameterSymbol)?.Type,
						InvocationExpressionSyntax invocation => (syntaxContext.SemanticModel.GetSymbolInfo(invocation).Symbol as IMethodSymbol)?.ReturnType,
						_ => null
					};
					INamedTypeSymbol? quantity = syntaxContext.SemanticModel.Compilation.GetTypeByMetadataName(typeof(Quantity<>).FullName!);
					bool resolved = type is INamedTypeSymbol named && SymbolEqualityComparer.Default.Equals(named.OriginalDefinition, quantity);
					return (isInvocation, resolved);
				});
			context.RegisterSourceOutput(observed.Collect(), static (output, symbols) =>
			{
				bool aliasResolved = symbols.Any(symbol => !symbol.IsInvocation && symbol.Resolved);
				bool factoryResolved = symbols.Any(symbol => symbol.IsInvocation && symbol.Resolved);
				string source = $$"""
					internal static class SemanticProbe
					{
						public const bool AliasResolved = {{aliasResolved.ToString().ToLowerInvariant()}};
						public const bool FactoryResolved = {{factoryResolved.ToString().ToLowerInvariant()}};
					}
					""";
				output.AddSource("SemanticProbe.g.cs", SourceText.From(source, Encoding.UTF8));
			});
		}
	}

	private static ArithmeticOperation[] ReadOperators(Compilation compilation)
	{
		INamedTypeSymbol extensions = compilation.GetTypeByMetadataName("DimensionalQuantities.Generated.ArithmeticExtensions")!;
		QuantityTypeReader reader = new(compilation);
		return extensions.GetMembers().OfType<IMethodSymbol>()
			.Where(method => method.MetadataName is "op_Multiply" or "op_Division")
			.Select(method =>
			{
				if (!reader.TryRead(method.Parameters[0].Type, out Dimension left, TestContext.Current!.Execution.CancellationToken)
					|| !reader.TryRead(method.Parameters[1].Type, out Dimension right, TestContext.Current!.Execution.CancellationToken)
					|| !reader.TryRead(method.ReturnType, out Dimension result, TestContext.Current!.Execution.CancellationToken))
				{
					throw new InvalidOperationException("Generated operator has an unreadable quantity signature.");
				}

				ArithmeticOperationKind kind = method.MetadataName == "op_Multiply" ? ArithmeticOperationKind.Multiply : ArithmeticOperationKind.Divide;
				return new ArithmeticOperation(kind, left, right, result);
			}).ToArray();
	}
}
