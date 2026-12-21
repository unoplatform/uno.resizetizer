using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Microsoft.Build.Framework;
using Microsoft.Build.Utilities;
using SkiaSharp;
using Xunit;

namespace Uno.Resizetizer.Tests
{
	[Collection(TargetPlatformCollection.Name)]
	public class GenerateSplashAndroidResourcesTests : MSBuildTaskTestFixture<GenerateSplashAndroidResources_v0>
	{
		readonly string _colors;
		readonly string _drawable;
		readonly string _drawable_v31;

		public GenerateSplashAndroidResourcesTests()
		{
			_colors = Path.Combine(DestinationDirectory, "values", "uno_colors.xml");
			_drawable = Path.Combine(DestinationDirectory, "drawable", "uno_splash_image.xml");
			_drawable_v31 = Path.Combine(DestinationDirectory, "drawable-v31", "uno_splash_image.xml");
		}

		protected GenerateSplashAndroidResources_v0 GetNewTask(ITaskItem splash) =>
			new()
			{
				UnoSplashScreen = new[] { splash },
				IntermediateOutputPath = DestinationDirectory,
				BuildEngine = this,
			};

		[Theory]
		[InlineData("#abcdef", "#ffabcdef")]
		[InlineData("Red", "#ffff0000")]
		public void XmlIsValid(string inputColor, string outputColor)
		{
			var splash = new TaskItem("images/appiconfg.svg", new Dictionary<string, string>
			{
				["BackgroundColor"] = inputColor,
			});

			var task = GetNewTask(splash);
			var success = task.Execute();
			Assert.True(success, LogErrorEvents.FirstOrDefault()?.Message);

			AssertColorsFile("uno_colors.xml", outputColor);
			AssertImageFile("uno_splash_image.xml", _drawable, "@drawable/appiconfg_png");
			AssertImageFile("uno_splash_image_v31.xml", _drawable_v31, "@drawable/appiconfg_png");
		}

		[Fact]
		public void AccentColorsDoNotChangeOutput()
		{
			var plain = new TaskItem("images/appiconfg.svg", new Dictionary<string, string> { ["BackgroundColor"] = "#abcdef" });
			Assert.True(GetNewTask(plain).Execute(), LogErrorEvents.FirstOrDefault()?.Message);
			var expectedColors = File.ReadAllText(_colors);
			var expectedDrawable = File.ReadAllText(_drawable);

			var accented = new TaskItem("images/appiconfg.svg", new Dictionary<string, string>
			{
				["BackgroundColor"] = "#abcdef",
				["AccentColor"] = "#FF4500",
				["DarkAccentColor"] = "#FFB347",
			});
			Assert.True(GetNewTask(accented).Execute(), LogErrorEvents.FirstOrDefault()?.Message);

			Assert.Equal(expectedColors, File.ReadAllText(_colors));
			Assert.Equal(expectedDrawable, File.ReadAllText(_drawable));
		}

		[Theory]
		[InlineData("tall_image.png", "20", "108")]
		[InlineData("wide_image.png", "108", "20")]
		public void XmlIsValidForNonSquare(string image, string width, string height)
		{
			var splash = new TaskItem("images/" + image, new Dictionary<string, string>
			{
				["BackgroundColor"] = "Red",
				["Link"] = "splash_image_drawable",
			});

			var task = GetNewTask(splash);
			var success = task.Execute();
			Assert.True(success, LogErrorEvents.FirstOrDefault()?.Message);

			AssertImageFile("uno_splash_image.xml", _drawable, "@drawable/splash_image_drawable_png", width, height);
			AssertImageFile("uno_splash_image_v31.xml", _drawable_v31, "@drawable/splash_image_drawable_png", width, height);
		}

		[Fact]
		public void SdkDefaultWhiteBackgroundIsWritten()
		{
			var splash = new TaskItem("images/appiconfg.svg", new Dictionary<string, string> { ["BackgroundColor"] = "#FFFFFF" });

			Assert.True(GetNewTask(splash).Execute(), LogErrorEvents.FirstOrDefault()?.Message);

			AssertColorsFile("uno_colors.xml", "#ffffffff");
		}

		[Fact]
		public void ColorIsIgnored()
		{
			var splash = new TaskItem("images/appiconfg.svg", new Dictionary<string, string> { ["Color"] = "#FF0000" });

			Assert.True(GetNewTask(splash).Execute(), LogErrorEvents.FirstOrDefault()?.Message);

			Assert.Contains(File.ReadAllLines(_colors), x => x.Contains("#00000000"));
		}

		[Fact]
		public void SplashWithoutColor()
		{
			var splash = new TaskItem("images/" + "tall_image.png", new Dictionary<string, string>
			{
				["Link"] = "splash_image_drawable",
			});

			var task = GetNewTask(splash);

			var success = task.Execute();
			Assert.True(success, LogErrorEvents.FirstOrDefault()?.Message);

			var hasTransparentColor = File.ReadAllLines(_colors).Any(x => x.Contains("#00000000"));

			Assert.True(hasTransparentColor);
		}

		[Theory]
		[InlineData(null, "appiconfg_png")]
		// Assets reaching aapt2 through @(AndroidResource) are lowercased by the Android SDK,
		// so the generated @drawable reference has to be lowercased to match.
		[InlineData("images/CustomAlias.svg", "customalias_png")]
		// Uno retargets the splash image to a drawable named the way its AndroidResourceNameEncoder encodes it
		[InlineData("images/splash-screen.svg", "splash_screen_png")]
		[InlineData("images/1splash.svg", "__1splash_png")]
		public void SplashScreenResectsAlias(string alias, string outputImage)
		{
			var splash = new TaskItem("images/appiconfg.svg", new Dictionary<string, string>
			{
				["Link"] = alias,
			});

			var task = GetNewTask(splash);
			var success = task.Execute();
			Assert.True(success, LogErrorEvents.FirstOrDefault()?.Message);

			AssertImageFile("uno_splash_image.xml", _drawable, $"@drawable/{outputImage}");
			AssertImageFile("uno_splash_image_v31.xml", _drawable_v31, $"@drawable/{outputImage}");
		}

		// https://github.com/unoplatform/uno.resizetizer/issues/293
		// The task runs on every build, so it must not touch outputs whose content is unchanged:
		// aapt2 would recompile them and the APK would be repackaged and reinstalled each time.
		[Fact]
		public void UnchangedOutputsAreNotRewritten()
		{
			var splash = new TaskItem("images/appiconfg.svg", new Dictionary<string, string> { ["BackgroundColor"] = "#abcdef" });
			Assert.True(GetNewTask(splash).Execute(), LogErrorEvents.FirstOrDefault()?.Message);

			var past = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
			foreach (var file in new[] { _colors, _drawable, _drawable_v31 })
			{
				File.SetLastWriteTimeUtc(file, past);
			}

			Assert.True(GetNewTask(splash).Execute(), LogErrorEvents.FirstOrDefault()?.Message);

			Assert.Equal(past, File.GetLastWriteTimeUtc(_colors));
			Assert.Equal(past, File.GetLastWriteTimeUtc(_drawable));
			Assert.Equal(past, File.GetLastWriteTimeUtc(_drawable_v31));
		}

		// The Android SDK's _ConvertResourcesCases rewrites these files in place in its own format
		[Fact]
		public void OutputsReformattedByAndroidAreNotRewritten()
		{
			var splash = new TaskItem("images/appiconfg.svg", new Dictionary<string, string> { ["BackgroundColor"] = "#abcdef" });
			Assert.True(GetNewTask(splash).Execute(), LogErrorEvents.FirstOrDefault()?.Message);

			var past = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
			var androidFormat = new XmlWriterSettings { OmitXmlDeclaration = true, Indent = false, Encoding = new UTF8Encoding(false) };
			foreach (var file in new[] { _colors, _drawable, _drawable_v31 })
			{
				var document = XDocument.Load(file);
				using (var writer = XmlWriter.Create(file, androidFormat))
				{
					document.Save(writer);
				}
				File.SetLastWriteTimeUtc(file, past);
			}

			Assert.True(GetNewTask(splash).Execute(), LogErrorEvents.FirstOrDefault()?.Message);

			Assert.Equal(past, File.GetLastWriteTimeUtc(_colors));
			Assert.Equal(past, File.GetLastWriteTimeUtc(_drawable));
			Assert.Equal(past, File.GetLastWriteTimeUtc(_drawable_v31));
		}

		[Fact]
		public void CorruptOutputsAreRewritten()
		{
			var splash = new TaskItem("images/appiconfg.svg", new Dictionary<string, string> { ["BackgroundColor"] = "#abcdef" });
			Assert.True(GetNewTask(splash).Execute(), LogErrorEvents.FirstOrDefault()?.Message);

			File.WriteAllText(_colors, "<resources>");

			Assert.True(GetNewTask(splash).Execute(), LogErrorEvents.FirstOrDefault()?.Message);

			AssertColorsFile("uno_colors.xml", "#ffabcdef");
		}

		[Fact]
		public void ChangedOutputsAreRewritten()
		{
			var splash = new TaskItem("images/appiconfg.svg", new Dictionary<string, string> { ["BackgroundColor"] = "#abcdef" });
			Assert.True(GetNewTask(splash).Execute(), LogErrorEvents.FirstOrDefault()?.Message);

			var past = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
			foreach (var file in new[] { _colors, _drawable, _drawable_v31 })
			{
				File.SetLastWriteTimeUtc(file, past);
			}

			var recolored = new TaskItem("images/appiconfg.svg", new Dictionary<string, string> { ["BackgroundColor"] = "Red" });
			Assert.True(GetNewTask(recolored).Execute(), LogErrorEvents.FirstOrDefault()?.Message);

			AssertColorsFile("uno_colors.xml", "#ffff0000");
			Assert.NotEqual(past, File.GetLastWriteTimeUtc(_colors));
			Assert.Equal(past, File.GetLastWriteTimeUtc(_drawable));
			Assert.Equal(past, File.GetLastWriteTimeUtc(_drawable_v31));
		}

		static readonly string[] NightDensities = { "mdpi", "hdpi", "xhdpi", "xxhdpi", "xxxhdpi" };

		string NightColors => Path.Combine(DestinationDirectory, "values-night", "uno_colors.xml");

		string NightDrawable_v31 => Path.Combine(DestinationDirectory, "drawable-night-v31", "uno_splash_image.xml");

		string NightImage(string density, string name) => Path.Combine(DestinationDirectory, "drawable-night-" + density, name + ".png");

		[Fact]
		public void NoDarkPropertiesWriteNoNightResources()
		{
			var splash = new TaskItem("images/appiconfg.svg", new Dictionary<string, string> { ["BackgroundColor"] = "#abcdef" });

			Assert.True(GetNewTask(splash).Execute(), LogErrorEvents.FirstOrDefault()?.Message);

			Assert.Equal(
				new[] { "drawable", "drawable-v31", "values" },
				Directory.GetDirectories(DestinationDirectory).Select(Path.GetFileName).OrderBy(x => x, StringComparer.Ordinal));
		}

		[Fact]
		public void DarkBackgroundColorWritesNightColor()
		{
			var splash = new TaskItem("images/appiconfg.svg", new Dictionary<string, string>
			{
				["BackgroundColor"] = "#abcdef",
				["DarkBackgroundColor"] = "#101010",
				["BaseSize"] = "100,100",
			});

			Assert.True(GetNewTask(splash).Execute(), LogErrorEvents.FirstOrDefault()?.Message);

			AssertColorsFile("uno_colors.xml", "#ffabcdef");
			AssertColorsFile("uno_colors.xml", "#ff101010", NightColors);
			AssertImageFile("uno_splash_image.xml", _drawable, "@drawable/appiconfg_png");
			AssertImageFile("uno_splash_image_v31.xml", _drawable_v31, "@drawable/appiconfg_png");
		}

		// The splash bitmap has the background color baked in, so dark mode needs its own copy drawn on the dark color
		[Fact]
		public void DarkBackgroundColorRedrawsTheImageOnTheDarkBackground()
		{
			var splash = new TaskItem("images/appiconfg.svg", new Dictionary<string, string>
			{
				["BackgroundColor"] = "#abcdef",
				["DarkBackgroundColor"] = "#101010",
				["BaseSize"] = "100,100",
			});

			Assert.True(GetNewTask(splash).Execute(), LogErrorEvents.FirstOrDefault()?.Message);

			var scales = new[] { 1.0, 1.5, 2.0, 3.0, 4.0 };
			for (var i = 0; i < NightDensities.Length; i++)
			{
				var size = (int)(100 * scales[i]);
				var image = NightImage(NightDensities[i], "appiconfg_png");
				AssertFileSize(image, size, size);

				using var bitmap = SKBitmap.Decode(image);
				Assert.Equal(SKColor.Parse("#101010"), bitmap.GetPixel(0, 0));
			}

			// Same drawable size as the light image, so the v31 layer list is shared
			Assert.False(File.Exists(NightDrawable_v31));
		}

		[Fact]
		public void DarkFileWritesNightImagesAndDrawable()
		{
			var splash = new TaskItem("images/appiconfg.svg", new Dictionary<string, string>
			{
				["BackgroundColor"] = "#abcdef",
				["DarkFile"] = "images/dotnet_bot.svg",
				["BaseSize"] = "100,100",
			});

			Assert.True(GetNewTask(splash).Execute(), LogErrorEvents.FirstOrDefault()?.Message);

			Assert.False(File.Exists(NightColors));
			foreach (var density in NightDensities)
			{
				Assert.True(File.Exists(NightImage(density, "appiconfg_png")), $"Missing night image for {density}");
			}

			// The night images replace the light one under the same name, so the light layer lists still apply
			AssertImageFile("uno_splash_image.xml", _drawable, "@drawable/appiconfg_png");
			AssertImageFile("uno_splash_image_v31.xml", NightDrawable_v31, "@drawable/appiconfg_png");
		}

		[Fact]
		public void DarkFileDrawableFollowsTheDarkImageShape()
		{
			var splash = new TaskItem("images/appiconfg.svg", new Dictionary<string, string>
			{
				["BackgroundColor"] = "Red",
				["DarkFile"] = "images/tall_image.png",
				["Link"] = "splash_image_drawable",
			});

			Assert.True(GetNewTask(splash).Execute(), LogErrorEvents.FirstOrDefault()?.Message);

			AssertImageFile("uno_splash_image_v31.xml", _drawable_v31, "@drawable/splash_image_drawable_png");
			AssertImageFile("uno_splash_image_v31.xml", NightDrawable_v31, "@drawable/splash_image_drawable_png", "20", "108");
		}

		// A bitmap without BaseSize is not resized, as the light image is copied to mdpi only
		[Fact]
		public void DarkBitmapIsCopiedLikeTheLightOne()
		{
			var splash = new TaskItem("images/appiconfg.svg", new Dictionary<string, string>
			{
				["DarkFile"] = "images/tall_image.png",
			});

			Assert.True(GetNewTask(splash).Execute(), LogErrorEvents.FirstOrDefault()?.Message);

			Assert.Equal(File.ReadAllBytes("images/tall_image.png"), File.ReadAllBytes(NightImage("mdpi", "appiconfg_png")));
			Assert.False(Directory.Exists(Path.GetDirectoryName(NightImage("xhdpi", "appiconfg_png"))));
		}

		[Fact]
		public void DarkFileAndColorWriteAllNightResources()
		{
			var splash = new TaskItem("images/appiconfg.svg", new Dictionary<string, string>
			{
				["BackgroundColor"] = "#abcdef",
				["DarkBackgroundColor"] = "#101010",
				["DarkFile"] = "images/dotnet_bot.svg",
				["BaseSize"] = "100,100",
			});

			Assert.True(GetNewTask(splash).Execute(), LogErrorEvents.FirstOrDefault()?.Message);

			AssertColorsFile("uno_colors.xml", "#ff101010", NightColors);
			AssertImageFile("uno_splash_image_v31.xml", NightDrawable_v31, "@drawable/appiconfg_png");

			using var bitmap = SKBitmap.Decode(NightImage("mdpi", "appiconfg_png"));
			Assert.Equal(SKColor.Parse("#101010"), bitmap.GetPixel(0, 0));
		}

		// The intermediate folder survives between builds, stale night resources would keep a dark splash around
		[Fact]
		public void RemovingDarkPropertiesRemovesNightResources()
		{
			var dark = new TaskItem("images/appiconfg.svg", new Dictionary<string, string>
			{
				["BackgroundColor"] = "#abcdef",
				["DarkBackgroundColor"] = "#101010",
				["DarkFile"] = "images/dotnet_bot.svg",
				["BaseSize"] = "100,100",
			});
			Assert.True(GetNewTask(dark).Execute(), LogErrorEvents.FirstOrDefault()?.Message);

			var light = new TaskItem("images/appiconfg.svg", new Dictionary<string, string> { ["BackgroundColor"] = "#abcdef" });
			Assert.True(GetNewTask(light).Execute(), LogErrorEvents.FirstOrDefault()?.Message);

			Assert.False(File.Exists(NightColors));
			Assert.False(File.Exists(NightDrawable_v31));
			foreach (var density in NightDensities)
			{
				Assert.False(File.Exists(NightImage(density, "appiconfg_png")), $"Stale night image for {density}");
			}
		}

		[Fact]
		public void RenamedSplashRemovesStaleNightImages()
		{
			var splash = new TaskItem("images/appiconfg.svg", new Dictionary<string, string>
			{
				["DarkBackgroundColor"] = "#101010",
				["BaseSize"] = "100,100",
			});
			Assert.True(GetNewTask(splash).Execute(), LogErrorEvents.FirstOrDefault()?.Message);

			var renamed = new TaskItem("images/appiconfg.svg", new Dictionary<string, string>
			{
				["DarkBackgroundColor"] = "#101010",
				["BaseSize"] = "100,100",
				["Link"] = "renamed",
			});
			Assert.True(GetNewTask(renamed).Execute(), LogErrorEvents.FirstOrDefault()?.Message);

			Assert.Equal(
				new[] { "renamed_png.png" },
				Directory.GetFiles(Path.GetDirectoryName(NightImage("mdpi", "x"))).Select(Path.GetFileName));
		}

		[Fact]
		public void UnchangedNightOutputsAreNotRewritten()
		{
			var splash = new TaskItem("images/appiconfg.svg", new Dictionary<string, string>
			{
				["DarkBackgroundColor"] = "#101010",
				["DarkFile"] = "images/dotnet_bot.svg",
				["BaseSize"] = "100,100",
			});
			Assert.True(GetNewTask(splash).Execute(), LogErrorEvents.FirstOrDefault()?.Message);

			var files = new[] { NightColors, NightDrawable_v31, NightImage("xhdpi", "appiconfg_png") };
			var past = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
			foreach (var file in files)
			{
				File.SetLastWriteTimeUtc(file, past);
			}

			Assert.True(GetNewTask(splash).Execute(), LogErrorEvents.FirstOrDefault()?.Message);

			foreach (var file in files)
			{
				Assert.Equal(past, File.GetLastWriteTimeUtc(file));
			}
		}

		void AssertColorsFile(string expectedFilename, string color, string actualFilename = null)
		{
			actualFilename ??= _colors;
			var expectedXml = File.ReadAllText($"testdata/androidsplash/" + expectedFilename)
				.Replace("{uno_splash_color}", color, StringComparison.OrdinalIgnoreCase);

			var actual = XElement.Load(actualFilename);
			var expected = XElement.Parse(expectedXml);

			Assert.True(XNode.DeepEquals(actual, expected), $"{actualFilename} did not match:\n{actual}");
		}

		void AssertImageFile(string expectedFilename, string actualFilename, string image, string width = "108", string height = "108")
		{
			var expectedXml = File.ReadAllText($"testdata/androidsplash/" + expectedFilename)
				.Replace("{drawable}", image, StringComparison.OrdinalIgnoreCase)
				.Replace("{width}", width, StringComparison.OrdinalIgnoreCase)
				.Replace("{height}", height, StringComparison.OrdinalIgnoreCase);

			var actual = XElement.Load(actualFilename);
			var expected = XElement.Parse(expectedXml);

			Assert.True(XNode.DeepEquals(actual, expected), $"{actualFilename} did not match:\n{actual}");
		}
	}
}
