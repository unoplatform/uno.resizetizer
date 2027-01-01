using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using Microsoft.Build.Framework;
using Microsoft.Build.Utilities;
using SkiaSharp;
using Xunit;

namespace Uno.Resizetizer.Tests
{
	[Collection(TargetPlatformCollection.Name)]
	public class GenerateSplashStoryboardTests : MSBuildTaskTestFixture<GenerateSplashStoryboard_v0>
	{
		readonly string _storyboard;

		public GenerateSplashStoryboardTests()
		{
			_storyboard = Path.Combine(DestinationDirectory, "MauiSplash.storyboard");
		}

		protected GenerateSplashStoryboard_v0 GetNewTask(ITaskItem splash) =>
			new()
			{
				OutputFile = _storyboard,
				UnoSplashScreen = new[] { splash },
				BuildEngine = this,
			};

		void AssertFile(string actualPath, string image, string r, string g, string b, string a)
		{
			using var actualStream = File.OpenRead(actualPath);
			var actual = XElement.Load(actualStream);

			using var expectedBuilder = new StringWriter();
			GenerateSplashStoryboard_v0.SubstituteStoryboard(expectedBuilder, image, r, g, b, a);
			var expected = XElement.Parse(expectedBuilder.ToString());

			Assert.True(XNode.DeepEquals(actual, expected), $"{actualPath} did not match:\n{actual}");
		}

		[Theory]
		[InlineData("#abcdef", "0.67058825", "0.8039216", "0.9372549", "1")]
		[InlineData("Green", "0", "0.5019608", "0", "1")]
		public void XmlIsValid(string inputColor, string r, string g, string b, string a)
		{
			var splash = new TaskItem("images/appiconfg.svg", new Dictionary<string, string>
			{
				["BackgroundColor"] = inputColor,
			});

			var task = GetNewTask(splash);
			var success = task.Execute();
			Assert.True(success, LogErrorEvents.FirstOrDefault()?.Message);

			AssertFile(_storyboard, "appiconfg.png", r, g, b, a);
		}

		[Fact]
		public void SdkDefaultWhiteBackgroundIsWritten()
		{
			var splash = new TaskItem("images/appiconfg.svg", new Dictionary<string, string> { ["BackgroundColor"] = "#FFFFFF" });

			Assert.True(GetNewTask(splash).Execute(), LogErrorEvents.FirstOrDefault()?.Message);

			AssertFile(_storyboard, "appiconfg.png", "1", "1", "1", "1");
		}

		[Fact]
		public void UnsetAndLegacyColorFallBackToWhite()
		{
			var splash = new TaskItem("images/appiconfg.svg", new Dictionary<string, string> { ["Color"] = "#FF0000" });

			Assert.True(GetNewTask(splash).Execute(), LogErrorEvents.FirstOrDefault()?.Message);

			AssertFile(_storyboard, "appiconfg.png", "1", "1", "1", "1");
		}

		[Theory]
		[InlineData(null, "appiconfg.png")]
		[InlineData("images/CustomAlias.svg", "CustomAlias.png")]
		public void SplashScreenResectsAlias(string alias, string outputImage)
		{
			var splash = new TaskItem("images/appiconfg.svg", new Dictionary<string, string>
			{
				["Link"] = alias,
			});

			var task = GetNewTask(splash);
			var success = task.Execute();
			Assert.True(success, LogErrorEvents.FirstOrDefault()?.Message);

			AssertFile(_storyboard, outputImage, "1", "1", "1", "1");
		}

		[Theory]
		[InlineData("tvos", "AppleTV", "com.apple.InterfaceBuilder.AppleTV.Storyboard")]
		[InlineData("ios", "iOS.CocoaTouch", "com.apple.InterfaceBuilder3.CocoaTouch.Storyboard.XIB")]
		[InlineData(null, "iOS.CocoaTouch", "com.apple.InterfaceBuilder3.CocoaTouch.Storyboard.XIB")]
		public void StoryboardTargetsThePlatformRuntime(string targetPlatform, string targetRuntime, string documentType)
		{
			var splash = new TaskItem("images/appiconfg.svg", new Dictionary<string, string> { ["BackgroundColor"] = "#FF0000" });

			var task = GetNewTask(splash);
			task.TargetPlatform = targetPlatform;
			Assert.True(task.Execute(), LogErrorEvents.FirstOrDefault()?.Message);

			var document = XElement.Load(_storyboard);
			Assert.Equal(targetRuntime, document.Attribute("targetRuntime")?.Value);
			Assert.Equal(documentType, document.Attribute("type")?.Value);

			var imageView = document.Descendants("imageView").Single();
			Assert.Equal("appiconfg.png", imageView.Attribute("image")?.Value);

			var resource = document.Descendants("resources").Single().Elements("image").Single();
			Assert.Equal("appiconfg.png", resource.Attribute("name")?.Value);

			var background = document.Descendants("color").Single(c => c.Attribute("key")?.Value == "backgroundColor");
			Assert.Equal("1", background.Attribute("red")?.Value);
			Assert.Equal("0", background.Attribute("green")?.Value);
		}

		string Catalog => Path.Combine(DestinationDirectory, "Assets.xcassets");

		string ColorSet => Path.Combine(Catalog, "UnoSplashBackgroundColor.colorset", "Contents.json");

		string ImageSet => Path.Combine(Catalog, "UnoSplashImage.imageset");

		[Fact]
		public void NoDarkPropertiesWriteNoAssetCatalog()
		{
			var splash = new TaskItem("images/appiconfg.svg", new Dictionary<string, string> { ["BackgroundColor"] = "#abcdef" });

			var task = GetNewTask(splash);
			Assert.True(task.Execute(), LogErrorEvents.FirstOrDefault()?.Message);

			Assert.False(Directory.Exists(Catalog));
			Assert.Empty(task.SplashAssets ?? []);
		}

		[Theory]
		[InlineData("ios")]
		[InlineData("tvos")]
		public void DarkPropertiesReferenceNamedAssets(string targetPlatform)
		{
			var splash = new TaskItem("images/appiconfg.svg", new Dictionary<string, string>
			{
				["BackgroundColor"] = "#abcdef",
				["DarkBackgroundColor"] = "#101010",
				["BaseSize"] = "100,100",
			});

			var task = GetNewTask(splash);
			task.TargetPlatform = targetPlatform;
			Assert.True(task.Execute(), LogErrorEvents.FirstOrDefault()?.Message);

			var document = XElement.Load(_storyboard);

			var imageView = document.Descendants("imageView").Single();
			Assert.Equal("UnoSplashImage", imageView.Attribute("image")?.Value);

			var background = document.Descendants("color").Single(c => c.Attribute("key")?.Value == "backgroundColor");
			Assert.Equal("UnoSplashBackgroundColor", background.Attribute("name")?.Value);
			Assert.Null(background.Attribute("red"));

			var resources = document.Descendants("resources").Single();
			Assert.Equal("UnoSplashImage", resources.Elements("image").Single().Attribute("name")?.Value);

			// Interface Builder keeps a design-time value of a named color, the light one
			var namedColor = resources.Elements("namedColor").Single();
			Assert.Equal("UnoSplashBackgroundColor", namedColor.Attribute("name")?.Value);
			Assert.Equal("0.67058825", namedColor.Element("color")?.Attribute("red")?.Value);
		}

		[Fact]
		public void DarkBackgroundColorWritesColorSetWithDarkAppearance()
		{
			var splash = new TaskItem("images/appiconfg.svg", new Dictionary<string, string>
			{
				["BackgroundColor"] = "#abcdef",
				["DarkBackgroundColor"] = "#80101010",
				["BaseSize"] = "100,100",
			});

			Assert.True(GetNewTask(splash).Execute(), LogErrorEvents.FirstOrDefault()?.Message);

			var colors = JsonNode.Parse(File.ReadAllText(ColorSet))!["colors"]!.AsArray();
			Assert.Equal(2, colors.Count);

			Assert.Null(colors[0]!["appearances"]);
			AssertComponents(colors[0]!, "0xAB", "0xCD", "0xEF", "1.000");

			AssertDarkAppearance(colors[1]!);
			AssertComponents(colors[1]!, "0x10", "0x10", "0x10", "0.502");
		}

		[Fact]
		public void UnsetBackgroundColorFallsBackToWhiteInTheColorSet()
		{
			var splash = new TaskItem("images/appiconfg.svg", new Dictionary<string, string>
			{
				["DarkBackgroundColor"] = "#101010",
				["BaseSize"] = "100,100",
			});

			Assert.True(GetNewTask(splash).Execute(), LogErrorEvents.FirstOrDefault()?.Message);

			var colors = JsonNode.Parse(File.ReadAllText(ColorSet))!["colors"]!.AsArray();
			AssertComponents(colors[0]!, "0xFF", "0xFF", "0xFF", "1.000");
		}

		[Fact]
		public void DarkFileOnlyKeepsTheLightColorInDarkMode()
		{
			var splash = new TaskItem("images/appiconfg.svg", new Dictionary<string, string>
			{
				["BackgroundColor"] = "#abcdef",
				["DarkFile"] = "images/dotnet_bot.svg",
				["BaseSize"] = "100,100",
			});

			Assert.True(GetNewTask(splash).Execute(), LogErrorEvents.FirstOrDefault()?.Message);

			var colors = JsonNode.Parse(File.ReadAllText(ColorSet))!["colors"]!.AsArray();
			AssertComponents(colors[0]!, "0xAB", "0xCD", "0xEF", "1.000");
			AssertComponents(colors[1]!, "0xAB", "0xCD", "0xEF", "1.000");
		}

		[Fact]
		public void DarkPropertiesWriteImageSetWithDarkAppearance()
		{
			var splash = new TaskItem("images/appiconfg.svg", new Dictionary<string, string>
			{
				["BackgroundColor"] = "#abcdef",
				["DarkBackgroundColor"] = "#101010",
				["DarkFile"] = "images/dotnet_bot.svg",
				["BaseSize"] = "100,100",
			});

			Assert.True(GetNewTask(splash).Execute(), LogErrorEvents.FirstOrDefault()?.Message);

			var images = JsonNode.Parse(File.ReadAllText(Path.Combine(ImageSet, "Contents.json")))!["images"]!.AsArray();
			Assert.Equal(6, images.Count);

			var light = images.Where(i => i!["appearances"] is null).ToArray();
			var dark = images.Where(i => i!["appearances"] is not null).ToArray();
			Assert.Equal(new[] { "1x", "2x", "3x" }, light.Select(i => (string)i!["scale"]));
			Assert.Equal(new[] { "1x", "2x", "3x" }, dark.Select(i => (string)i!["scale"]));

			foreach (var image in dark)
			{
				AssertDarkAppearance(image!);
			}

			for (var i = 0; i < 3; i++)
			{
				var size = 100 * (i + 1);
				AssertFileSize(Path.Combine(ImageSet, (string)light[i]!["filename"]), size, size);
				Assert.True(File.Exists(Path.Combine(ImageSet, (string)dark[i]!["filename"])));
			}

			using var lightBitmap = SKBitmap.Decode(Path.Combine(ImageSet, (string)light[0]!["filename"]));
			Assert.Equal(SKColor.Parse("#abcdef"), lightBitmap.GetPixel(0, 0));

			using var darkBitmap = SKBitmap.Decode(Path.Combine(ImageSet, (string)dark[0]!["filename"]));
			Assert.Equal(SKColor.Parse("#101010"), darkBitmap.GetPixel(0, 0));
		}

		// A bitmap without BaseSize is not resized: like the light bundle image, it is used as is at 1x
		[Fact]
		public void BitmapWithoutBaseSizeIsCopiedAt1x()
		{
			var splash = new TaskItem("images/tall_image.png", new Dictionary<string, string>
			{
				["DarkFile"] = "images/wide_image.png",
			});

			Assert.True(GetNewTask(splash).Execute(), LogErrorEvents.FirstOrDefault()?.Message);

			var images = JsonNode.Parse(File.ReadAllText(Path.Combine(ImageSet, "Contents.json")))!["images"]!.AsArray();
			Assert.Equal(new[] { "1x", "1x" }, images.Select(i => (string)i!["scale"]));

			Assert.Equal(File.ReadAllBytes("images/tall_image.png"), File.ReadAllBytes(Path.Combine(ImageSet, (string)images[0]!["filename"])));
			Assert.Equal(File.ReadAllBytes("images/wide_image.png"), File.ReadAllBytes(Path.Combine(ImageSet, (string)images[1]!["filename"])));
		}

		[Fact]
		public void SplashAssetsAreLinkedIntoTheAssetCatalog()
		{
			var splash = new TaskItem("images/appiconfg.svg", new Dictionary<string, string>
			{
				["DarkBackgroundColor"] = "#101010",
				["BaseSize"] = "100,100",
			});

			var task = GetNewTask(splash);
			Assert.True(task.Execute(), LogErrorEvents.FirstOrDefault()?.Message);

			var files = Directory.GetFiles(Catalog, "*", SearchOption.AllDirectories).OrderBy(x => x, System.StringComparer.Ordinal).ToArray();
			Assert.Equal(files, task.SplashAssets.Select(i => i.ItemSpec).OrderBy(x => x, System.StringComparer.Ordinal));

			foreach (var item in task.SplashAssets)
			{
				var expected = "Assets.xcassets/" + Path.GetRelativePath(Catalog, item.ItemSpec).Replace('\\', '/');
				Assert.Equal(expected, item.GetMetadata("Link"));
			}

			Assert.Contains(task.SplashAssets, i => i.GetMetadata("Link") == "Assets.xcassets/UnoSplashBackgroundColor.colorset/Contents.json");
			Assert.Contains(task.SplashAssets, i => i.GetMetadata("Link") == "Assets.xcassets/UnoSplashImage.imageset/Contents.json");
		}

		// The intermediate folder survives between builds, a stale catalog would keep a dark splash around
		[Fact]
		public void RemovingDarkPropertiesRemovesTheAssetCatalog()
		{
			var dark = new TaskItem("images/appiconfg.svg", new Dictionary<string, string>
			{
				["DarkBackgroundColor"] = "#101010",
				["BaseSize"] = "100,100",
			});
			Assert.True(GetNewTask(dark).Execute(), LogErrorEvents.FirstOrDefault()?.Message);

			var light = new TaskItem("images/appiconfg.svg", new Dictionary<string, string> { ["BackgroundColor"] = "#abcdef" });
			Assert.True(GetNewTask(light).Execute(), LogErrorEvents.FirstOrDefault()?.Message);

			Assert.False(Directory.Exists(Path.Combine(Catalog, "UnoSplashBackgroundColor.colorset")));
			Assert.False(Directory.Exists(ImageSet));
			AssertFile(_storyboard, "appiconfg.png", "0.67058825", "0.8039216", "0.9372549", "1");
		}

		static void AssertDarkAppearance(JsonNode entry)
		{
			var appearance = entry["appearances"]!.AsArray().Single()!;
			Assert.Equal("luminosity", (string)appearance["appearance"]);
			Assert.Equal("dark", (string)appearance["value"]);
		}

		static void AssertComponents(JsonNode entry, string red, string green, string blue, string alpha)
		{
			var color = entry["color"]!;
			Assert.Equal("srgb", (string)color["color-space"]);

			var components = color["components"]!;
			Assert.Equal(red, (string)components["red"]);
			Assert.Equal(green, (string)components["green"]);
			Assert.Equal(blue, (string)components["blue"]);
			Assert.Equal(alpha, (string)components["alpha"]);
		}
	}
}
