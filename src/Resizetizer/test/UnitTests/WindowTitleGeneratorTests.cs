using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Resizetizer.Generators;
using Xunit;

namespace Uno.Resizetizer.Tests
{
	public class WindowTitleGeneratorTests
	{
		[Theory]
		[InlineData("MyApp", "MyApp")]
		[InlineData("Company.MyApp", "Company.MyApp")]
		[InlineData("my-app", "my_app")]
		[InlineData("My App", "My_App")]
		[InlineData("Company.6.3QA", "Company._6._3QA")]
		[InlineData("class", "_class")]
		public void GeneratedWindowExtensionsCompile(string rootNamespace, string expectedNamespace)
		{
			// The generated code only needs Window to exist; its body is for WinAppSDK only.
			var windowStub = CSharpSyntaxTree.ParseText("namespace Microsoft.UI.Xaml { public class Window { } }");
			var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES"))
				.Split(Path.PathSeparator)
				.Select(path => MetadataReference.CreateFromFile(path));
			var compilation = CSharpCompilation.Create(
				"TestApp",
				new[] { windowStub },
				references,
				new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

			var options = new TestOptionsProvider(new Dictionary<string, string>
			{
				["build_property.RootNamespace"] = rootNamespace,
			});
			var driver = CSharpGeneratorDriver.Create(
				new[] { new WindowTitleGenerator().AsSourceGenerator() },
				optionsProvider: options);

			driver.RunGeneratorsAndUpdateCompilation(compilation, out var output, out _);

			var errors = output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
			Assert.Empty(errors);
			Assert.NotNull(output.GetTypeByMetadataName($"{expectedNamespace}.WindowExtensions"));
		}

		private sealed class TestOptionsProvider : AnalyzerConfigOptionsProvider
		{
			private readonly TestOptions _options;

			public TestOptionsProvider(Dictionary<string, string> values) => _options = new TestOptions(values);

			public override AnalyzerConfigOptions GlobalOptions => _options;

			public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => _options;

			public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => _options;
		}

		private sealed class TestOptions : AnalyzerConfigOptions
		{
			private readonly Dictionary<string, string> _values;

			public TestOptions(Dictionary<string, string> values) => _values = values;

			public override bool TryGetValue(string key, out string value) => _values.TryGetValue(key, out value);
		}
	}
}
