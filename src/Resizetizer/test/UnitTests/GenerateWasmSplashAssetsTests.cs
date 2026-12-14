using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Build.Framework;
using Microsoft.Build.Utilities;
using SkiaSharp;
using Xunit;

namespace Uno.Resizetizer.Tests
{
	[Collection(TargetPlatformCollection.Name)]
	public class GenerateWasmSplashAssetsTests : MSBuildTaskTestFixture<GenerateWasmSplashAssets_v0>
	{
		const string UserManifest = "var UnoAppManifest = {\n    splashScreenImage: \"old.png\",\n    splashScreenColor: \"#123456\",\n    displayName: \"MyApp\",\n}";

		string OutputFile => Path.Combine(DestinationDirectory, "out", "UnoAppManifest.js");

		GenerateWasmSplashAssets_v0 CreateRunTask(Dictionary<string, string> metadata, string userManifest = UserManifest, string image = "images/dotnet_logo.svg")
		{
			Directory.CreateDirectory(DestinationDirectory);
			var manifestPath = Path.Combine(DestinationDirectory, "AppManifest.js");
			File.WriteAllText(manifestPath, userManifest);

			return new GenerateWasmSplashAssets_v0
			{
				IntermediateOutputPath = DestinationDirectory,
				OutputFile = OutputFile,
				UnoSplashScreen = new ITaskItem[] { new TaskItem(image, metadata) },
				EmbeddedResources = new ITaskItem[] { new TaskItem(manifestPath) },
				BuildEngine = this,
			};
		}

		string Run(Dictionary<string, string> metadata, string userManifest = UserManifest, string image = "images/dotnet_logo.svg")
		{
			var task = CreateRunTask(metadata, userManifest, image);

			Assert.True(task.Execute(), LogErrorEvents.FirstOrDefault()?.Message);
			return File.ReadAllText(OutputFile);
		}

		static string Manifest(params string[] lines) =>
			"var UnoAppManifest = {" + Environment.NewLine
			+ string.Concat(lines.Select(l => "    " + l + "," + Environment.NewLine))
			+ "}";

		[Fact]
		public void SvgSplashScreenIsAlsoWrittenAsVectorImage()
		{
			var result = Run(new() { ["BaseSize"] = "100,100" });

			Assert.Contains("splashScreenImage: \"dotnet_logo.scale-200.png\"", result);
			Assert.Contains("splashScreenVectorImage: \"dotnet_logo.svg\"", result);
			AssertFileExists("dotnet_logo.svg");
			AssertFileContains("dotnet_logo.svg", "width=\"200\"", "height=\"200\"");
		}

		[Fact]
		public void VectorImagesAreTaskOutputsLinkedAtTheAppRoot()
		{
			var task = CreateRunTask(new() { ["DarkFile"] = "images/appiconfg.svg" });

			Assert.True(task.Execute(), LogErrorEvents.FirstOrDefault()?.Message);

			Assert.Equal(
				new[] { "dotnet_logo.svg", "appiconfg.svg" },
				task.VectorImages.Select(i => i.GetMetadata("Link")));
			Assert.All(task.VectorImages, i => Assert.True(File.Exists(i.ItemSpec), i.ItemSpec));
		}

		[Fact]
		public void PngSplashScreenHasNoVectorImage()
		{
			var result = Run(new() { ["BackgroundColor"] = "#FFFFFF" }, image: "images/camera.png");

			Assert.Contains("splashScreenImage: \"camera.scale-200.png\"", result);
			Assert.DoesNotContain("splashScreenVectorImage", result);
		}

		[Fact]
		public void PngDarkFileHasNoDarkVectorImage()
		{
			var result = Run(new() { ["DarkFile"] = "images/camera.png" });

			Assert.Contains("splashScreenVectorImage: \"dotnet_logo.svg\"", result);
			Assert.DoesNotContain("splashScreenVectorImageDark", result);
		}

		[Theory]
		[InlineData("false")]
		[InlineData("False")]
		public void WasmVectorImageFalseKeepsThePng(string value)
		{
			var result = Run(new() { ["WasmVectorImage"] = value, ["DarkFile"] = "images/appiconfg.svg" });

			Assert.DoesNotContain("splashScreenVectorImage", result);
			AssertFileNotExists("dotnet_logo.svg");
		}

		[Fact]
		public void UserVectorImageIsKeptWhenNoneIsGenerated()
		{
			var result = Run(
				new() { ["WasmVectorImage"] = "false" },
				"var UnoAppManifest = {\n    splashScreenVectorImage: \"mine.svg\",\n}");

			Assert.Contains("splashScreenVectorImage: \"mine.svg\"", result);
		}

		[Theory]
		[InlineData("WasmScale")]
		[InlineData("Scale")]
		public void VectorImageUsesTheWasmSplashScale(string key)
		{
			Run(new() { ["BaseSize"] = "100,100", [key] = "0.5" });

			AssertFileContains("dotnet_logo.svg", "scale(0.5)");
		}

		[Fact]
		public void WasmScaleOverridesScale()
		{
			Run(new() { ["BaseSize"] = "100,100", ["Scale"] = "0.5", ["WasmScale"] = "0.25" });

			AssertFileContains("dotnet_logo.svg", "scale(0.25)");
		}

		[Fact]
		public void SvgWithExternalReferencesFallsBackToThePng()
		{
			Directory.CreateDirectory(DestinationDirectory);
			var image = Path.Combine(DestinationDirectory, "src", "external.svg");
			Directory.CreateDirectory(Path.GetDirectoryName(image)!);
			File.WriteAllText(image, "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"10\" height=\"10\"><image href=\"logo.png\" width=\"10\" height=\"10\"/></svg>");

			var result = Run(new(), image: image);

			Assert.Contains("splashScreenImage: \"external.scale-200.png\"", result);
			Assert.DoesNotContain("splashScreenVectorImage", result);
			Assert.Contains(LogMessageEvents, e => e.Message.Contains("logo.png"));
		}

		[Fact]
		public void ManifestIsUnchangedWithoutDarkMetadata()
		{
			var result = Run(new() { ["BackgroundColor"] = "#512BD4" });

			Assert.Equal(
				Manifest(
					"splashScreenImage: \"dotnet_logo.scale-200.png\"",
					"splashScreenColor: \"#512bd4\"",
					"displayName: \"MyApp\"",
					"splashScreenVectorImage: \"dotnet_logo.svg\""),
				result);
		}

		[Fact]
		public void DarkBackgroundColorAddsThemeBackgrounds()
		{
			var result = Run(new() { ["BackgroundColor"] = "#FFFFFF", ["DarkBackgroundColor"] = "#101010" });

			Assert.Equal(
				Manifest(
					"splashScreenImage: \"dotnet_logo.scale-200.png\"",
					"splashScreenColor: \"#ffffff\"",
					"displayName: \"MyApp\"",
					"lightThemeBackgroundColor: \"#ffffff\"",
					"darkThemeBackgroundColor: \"#101010\"",
					"splashScreenVectorImage: \"dotnet_logo.svg\""),
				result);
		}

		[Fact]
		public void DarkBackgroundColorWithoutColorOnlyWritesDarkBackground()
		{
			var result = Run(new() { ["DarkBackgroundColor"] = "#101010" }, "var UnoAppManifest = {\n    displayName: \"MyApp\",\n}");

			Assert.DoesNotContain("lightThemeBackgroundColor", result);
			Assert.Contains("darkThemeBackgroundColor: \"#101010\"", result);
			Assert.DoesNotContain("splashScreenColor", result);
		}

		[Fact]
		public void DarkBackgroundColorAlphaIsStripped()
		{
			var result = Run(new() { ["BackgroundColor"] = "#80FFFFFF", ["DarkBackgroundColor"] = "#80101010" });

			Assert.Contains("lightThemeBackgroundColor: \"#ffffff\"", result);
			Assert.Contains("darkThemeBackgroundColor: \"#101010\"", result);
		}

		[Fact]
		public void DarkFileAddsDarkSplashImage()
		{
			var result = Run(new() { ["BackgroundColor"] = "#FFFFFF", ["DarkFile"] = "images/appiconfg.svg" });

			Assert.Equal(
				Manifest(
					"splashScreenImage: \"dotnet_logo.scale-200.png\"",
					"splashScreenColor: \"#ffffff\"",
					"displayName: \"MyApp\"",
					"splashScreenImageDark: \"appiconfg.scale-200.png\"",
					"splashScreenVectorImage: \"dotnet_logo.svg\"",
					"splashScreenVectorImageDark: \"appiconfg.svg\""),
				result);
		}

		[Fact]
		public void DarkFileAndColorWriteAllKeys()
		{
			var result = Run(new()
			{
				["BackgroundColor"] = "#FFFFFF",
				["DarkBackgroundColor"] = "#101010",
				["DarkFile"] = "images/appiconfg.svg",
			});

			Assert.Equal(
				Manifest(
					"splashScreenImage: \"dotnet_logo.scale-200.png\"",
					"splashScreenColor: \"#ffffff\"",
					"displayName: \"MyApp\"",
					"lightThemeBackgroundColor: \"#ffffff\"",
					"darkThemeBackgroundColor: \"#101010\"",
					"splashScreenImageDark: \"appiconfg.scale-200.png\"",
					"splashScreenVectorImage: \"dotnet_logo.svg\"",
					"splashScreenVectorImageDark: \"appiconfg.svg\""),
				result);
		}

		[Fact]
		public void UserProvidedKeysArePreserved()
		{
			var result = Run(
				new() { ["BackgroundColor"] = "#FFFFFF", ["DarkBackgroundColor"] = "#101010" },
				"var UnoAppManifest = {\n    displayName: \"MyApp\",\n    lightThemeBackgroundColor: \"#ABCDEF\",\n    custom: \"x\",\n}");

			Assert.Contains("displayName: \"MyApp\"", result);
			Assert.Contains("custom: \"x\"", result);
		}

		[Fact]
		public void ColorIsIgnoredOnSplashScreen()
		{
			var result = Run(new() { ["Color"] = "#111111" }, "var UnoAppManifest = {\n    displayName: \"MyApp\",\n}");

			Assert.DoesNotContain("splashScreenColor", result);
			Assert.DoesNotContain("#111111", result);
		}

		[Fact]
		public void ColorDoesNotOverrideBackgroundColor()
		{
			var result = Run(new() { ["Color"] = "#111111", ["BackgroundColor"] = "#512BD4" });

			Assert.Contains("splashScreenColor: \"#512bd4\"", result);
			Assert.DoesNotContain("#111111", result);
		}

		[Theory]
		[InlineData(null)]
		[InlineData("")]
		[InlineData("transparent")]
		[InlineData("Transparent")]
		[InlineData("#00000000")]
		[InlineData("#00FFFFFF")]
		public void UnsetBackgroundWritesNoColorKeys(string? background)
		{
			var metadata = new Dictionary<string, string>();
			if (background is not null)
			{
				metadata["BackgroundColor"] = background;
			}

			var result = Run(metadata, "var UnoAppManifest = {\n    displayName: \"MyApp\",\n}");

			Assert.Equal(
				Manifest(
					"displayName: \"MyApp\"",
					"splashScreenImage: \"dotnet_logo.scale-200.png\"",
					"splashScreenVectorImage: \"dotnet_logo.svg\""),
				result);
		}

		[Fact]
		public void TransparentDarkBackgroundIsTreatedAsUnset()
		{
			var result = Run(new() { ["BackgroundColor"] = "#FFFFFF", ["DarkBackgroundColor"] = "#00000000" });

			Assert.DoesNotContain("darkThemeBackgroundColor", result);
			Assert.DoesNotContain("lightThemeBackgroundColor", result);
			Assert.Contains("splashScreenColor: \"#ffffff\"", result);
		}

		[Fact]
		public void DarkBackgroundWithUnsetBackgroundOnlyWritesDarkKey()
		{
			var result = Run(new() { ["DarkBackgroundColor"] = "#101010" }, "var UnoAppManifest = {\n    displayName: \"MyApp\",\n}");

			Assert.Equal(
				Manifest(
					"displayName: \"MyApp\"",
					"splashScreenImage: \"dotnet_logo.scale-200.png\"",
					"darkThemeBackgroundColor: \"#101010\"",
					"splashScreenVectorImage: \"dotnet_logo.svg\""),
				result);
		}

		[Fact]
		public void DarkBackgroundWithBackgroundColorWritesBothThemes()
		{
			var result = Run(new() { ["BackgroundColor"] = "#FFFFFF", ["DarkBackgroundColor"] = "#101010" });

			Assert.Contains("splashScreenColor: \"#ffffff\"", result);
			Assert.Contains("lightThemeBackgroundColor: \"#ffffff\"", result);
			Assert.Contains("darkThemeBackgroundColor: \"#101010\"", result);
		}

		[Fact]
		public void InvalidDarkBackgroundColorThrows() =>
			Assert.Throws<InvalidDataException>(() => Run(new() { ["DarkBackgroundColor"] = "not-a-color" }));

		[Fact]
		public void AccentColorWritesAccentKey()
		{
			var result = Run(new() { ["BackgroundColor"] = "#512BD4", ["AccentColor"] = "#FF4500" });

			Assert.Equal(
				Manifest(
					"splashScreenImage: \"dotnet_logo.scale-200.png\"",
					"splashScreenColor: \"#512bd4\"",
					"displayName: \"MyApp\"",
					"accentColor: \"#ff4500\"",
					"splashScreenVectorImage: \"dotnet_logo.svg\""),
				result);
		}

		[Fact]
		public void DarkAccentColorWritesDarkAccentKey()
		{
			var result = Run(new() { ["BackgroundColor"] = "#512BD4", ["DarkAccentColor"] = "#FFB347" });

			Assert.Equal(
				Manifest(
					"splashScreenImage: \"dotnet_logo.scale-200.png\"",
					"splashScreenColor: \"#512bd4\"",
					"displayName: \"MyApp\"",
					"darkThemeAccentColor: \"#ffb347\"",
					"splashScreenVectorImage: \"dotnet_logo.svg\""),
				result);
		}

		[Fact]
		public void AccentColorsCombineWithBackgroundsAndDarkFile()
		{
			var result = Run(new()
			{
				["BackgroundColor"] = "#FFFFFF",
				["DarkBackgroundColor"] = "#101010",
				["AccentColor"] = "#FF4500",
				["DarkAccentColor"] = "#FFB347",
				["DarkFile"] = "images/appiconfg.svg",
			});

			Assert.Equal(
				Manifest(
					"splashScreenImage: \"dotnet_logo.scale-200.png\"",
					"splashScreenColor: \"#ffffff\"",
					"displayName: \"MyApp\"",
					"lightThemeBackgroundColor: \"#ffffff\"",
					"darkThemeBackgroundColor: \"#101010\"",
					"accentColor: \"#ff4500\"",
					"darkThemeAccentColor: \"#ffb347\"",
					"splashScreenImageDark: \"appiconfg.scale-200.png\"",
					"splashScreenVectorImage: \"dotnet_logo.svg\"",
					"splashScreenVectorImageDark: \"appiconfg.svg\""),
				result);
		}

		[Fact]
		public void AccentColorAlphaIsStripped()
		{
			var result = Run(new() { ["AccentColor"] = "#80FF4500" });

			Assert.Contains("accentColor: \"#ff4500\"", result);
		}

		[Theory]
		[InlineData(null)]
		[InlineData("")]
		[InlineData("transparent")]
		[InlineData("Transparent")]
		[InlineData("#00000000")]
		[InlineData("#00FFFFFF")]
		public void UnsetAccentColorsWriteNoAccentKeys(string? accent)
		{
			var metadata = new Dictionary<string, string> { ["BackgroundColor"] = "#512BD4" };
			if (accent is not null)
			{
				metadata["AccentColor"] = accent;
				metadata["DarkAccentColor"] = accent;
			}

			var result = Run(metadata);

			Assert.Equal(
				Manifest(
					"splashScreenImage: \"dotnet_logo.scale-200.png\"",
					"splashScreenColor: \"#512bd4\"",
					"displayName: \"MyApp\"",
					"splashScreenVectorImage: \"dotnet_logo.svg\""),
				result);
		}

		[Fact]
		public void UnsetAccentColorKeepsUserAccentKeys()
		{
			var result = Run(
				new() { ["AccentColor"] = "transparent" },
				"var UnoAppManifest = {\n    accentColor: \"#ABCDEF\",\n    darkThemeAccentColor: \"#123456\",\n}");

			Assert.Contains("accentColor: \"#ABCDEF\"", result);
			Assert.Contains("darkThemeAccentColor: \"#123456\"", result);
		}

		[Fact]
		public void AccentColorsReplaceUserAccentKeysAndKeepOthers()
		{
			var result = Run(
				new() { ["AccentColor"] = "#FF4500", ["DarkAccentColor"] = "#FFB347" },
				"var UnoAppManifest = {\n    accentColor: \"#ABCDEF\",\n    darkThemeAccentColor: \"#123456\",\n    custom: \"x\",\n}");

			Assert.Contains("accentColor: \"#ff4500\"", result);
			Assert.Contains("darkThemeAccentColor: \"#ffb347\"", result);
			Assert.Contains("custom: \"x\"", result);
			Assert.DoesNotContain("#ABCDEF", result);
			Assert.DoesNotContain("#123456", result);
		}

		[Theory]
		[InlineData("AccentColor")]
		[InlineData("DarkAccentColor")]
		public void InvalidAccentColorThrows(string key) =>
			Assert.Throws<InvalidDataException>(() => Run(new() { [key] = "not-a-color" }));

		[Fact]
		public void SplashScreenItemParsesAccentColors()
		{
			var item = new TaskItem("images/dotnet_logo.svg", new Dictionary<string, string> { ["AccentColor"] = "#FF4500", ["DarkAccentColor"] = "#FFB347" });
			var info = ResizeImageInfo.ParseSplashScreen(item);

			Assert.Equal(SKColor.Parse("#FF4500"), info.AccentColor);
			Assert.Equal(SKColor.Parse("#FFB347"), info.DarkAccentColor);
		}

		[Fact]
		public void SplashScreenItemParsesBackgroundColorIntoColor()
		{
			var item = new TaskItem("images/dotnet_logo.svg", new Dictionary<string, string> { ["BackgroundColor"] = "#512BD4", ["Color"] = "#111111" });
			var info = ResizeImageInfo.ParseSplashScreen(item);

			Assert.Equal(SKColor.Parse("#512BD4"), info.Color);
		}

		[Fact]
		public void SplashScreenItemIgnoresColor()
		{
			var item = new TaskItem("images/dotnet_logo.svg", new Dictionary<string, string> { ["Color"] = "#111111" });

			Assert.Null(ResizeImageInfo.ParseSplashScreen(item).Color);
		}

		[Fact]
		public void ResizedSplashImageUsesBackgroundColor()
		{
			var item = new TaskItem("images/dotnet_logo.svg", new Dictionary<string, string>
			{
				["IsSplashScreen"] = "true",
				["BackgroundColor"] = "#512BD4",
				["Color"] = "#111111",
			});

			Assert.Equal(SKColor.Parse("#512BD4"), ResizeImageInfo.Parse(item).Color);
		}

		[Fact]
		public void IconKeepsColor()
		{
			var item = new TaskItem("images/dotnet_logo.svg", new Dictionary<string, string> { ["Color"] = "#512BD4", ["BackgroundColor"] = "#111111" });

			Assert.Equal(SKColor.Parse("#512BD4"), ResizeImageInfo.Parse(item).Color);
		}

		[Fact]
		public void MissingDarkFileThrows() =>
			Assert.Throws<FileNotFoundException>(() => Run(new() { ["DarkFile"] = "images/nope.svg" }));

		[Theory]
		[InlineData("dotnet_logo", "appiconfg")]
		public void DarkSplashImageIsGeneratedLikeTheLightOne(string light, string dark)
		{
			var metadata = new Dictionary<string, string>
			{
				["BaseSize"] = "100,100",
				["Resize"] = "true",
				["IsSplashScreen"] = "true",
				["Link"] = "",
			};

			var task = new ResizetizeImages_v0
			{
				TargetFramework = "wasm",
				PlatformType = "wasm",
				IntermediateOutputPath = DestinationDirectory,
				IntermediateOutputIconPath = DestinationDirectory,
				InputsFile = new[] { "unoimage.inputs", "unosplash.inputs" },
				Images = new ITaskItem[]
				{
					new TaskItem($"images/{light}.svg", metadata),
					new TaskItem($"images/{dark}.svg", metadata),
				},
				BuildEngine = this,
			};

			Assert.True(task.Execute(), LogErrorEvents.FirstOrDefault()?.Message);

			AssertFileSize($"{light}.scale-200.png", 200, 200);
			AssertFileSize($"{dark}.scale-200.png", 200, 200);
		}
	}
}
