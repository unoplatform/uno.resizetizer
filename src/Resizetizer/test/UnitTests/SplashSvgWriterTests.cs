using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Microsoft.Build.Framework;
using Microsoft.Build.Utilities;
using SkiaSharp;
using Svg.Skia;
using Xunit;

namespace Uno.Resizetizer.Tests
{
	[Collection(TargetPlatformCollection.Name)]
	public class SplashSvgWriterTests : MSBuildTaskTestFixture<ResizetizeImages_v0>
	{
		static readonly XNamespace Svg = "http://www.w3.org/2000/svg";

		string Write(string image, SKSize? baseSize = null, double foregroundScale = 1.0, SKColor? tint = null)
		{
			Directory.CreateDirectory(DestinationDirectory);
			var destination = Path.Combine(DestinationDirectory, Path.GetFileName(image));

			var reason = SplashSvgWriter.Write(image, baseSize, foregroundScale, tint, destination);

			Assert.True(reason is null, reason);
			return destination;
		}

		static XElement Root(string file) => XDocument.Load(file).Root!;

		static double Number(XElement element, string attribute) =>
			double.Parse(element.Attribute(attribute)!.Value, CultureInfo.InvariantCulture);

		[Fact]
		public void IntrinsicSizeIsTheScale200PngSize()
		{
			var root = Root(Write("images/dotnet_logo.svg", new SKSize(100, 100)));

			Assert.Equal("200", root.Attribute("width")?.Value);
			Assert.Equal("200", root.Attribute("height")?.Value);
			Assert.Equal("0 0 200 200", root.Attribute("viewBox")?.Value);
		}

		[Fact]
		public void IntrinsicSizeWithoutBaseSizeIsTwiceTheImage()
		{
			var root = Root(Write("images/dotnet_logo.svg"));

			Assert.Equal("912", root.Attribute("width")?.Value);
			Assert.Equal("912", root.Attribute("height")?.Value);
		}

		string WideSvg()
		{
			Directory.CreateDirectory(DestinationDirectory);
			var source = Path.Combine(DestinationDirectory, "src", "wide.svg");
			Directory.CreateDirectory(Path.GetDirectoryName(source)!);
			File.WriteAllText(source, "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 400 100\"><rect x=\"10\" y=\"10\" width=\"380\" height=\"80\" rx=\"20\" fill=\"#512BD4\"/></svg>");
			return source;
		}

		[Fact]
		public void CanvasIsTheImageFittedInBaseSize()
		{
			// Like the PNG: a wide image fills the width of BaseSize, and the canvas is only as tall as the image
			var root = Root(Write(WideSvg(), new SKSize(100, 100)));
			var image = root.Descendants(Svg + "svg").Single();

			Assert.Equal("0 0 200 50", root.Attribute("viewBox")?.Value);
			Assert.Equal("0", image.Attribute("x")?.Value);
			Assert.Equal("0", image.Attribute("y")?.Value);
			Assert.Equal("200", image.Attribute("width")?.Value);
			Assert.Equal("50", image.Attribute("height")?.Value);
		}

		[Fact]
		public void OriginalContentIsKept()
		{
			var root = Root(Write("images/dotnet_logo.svg", new SKSize(100, 100)));
			var image = root.Descendants(Svg + "svg").Single();

			Assert.Equal("0 0 456 456", image.Attribute("viewBox")?.Value);
			Assert.Equal(
				XDocument.Load("images/dotnet_logo.svg").Root!.Elements().Count(),
				image.Elements().Count());
		}

		[Fact]
		public void NoTintOrScaleWritesNoFilterOrTransform()
		{
			var root = Root(Write("images/dotnet_logo.svg", new SKSize(100, 100)));

			Assert.Empty(root.Descendants(Svg + "filter"));
			Assert.DoesNotContain(root.Descendants(), e => e.Attribute("transform") is { } t && t.Value.Contains("scale"));
		}

		[Fact]
		public void ForegroundScaleScalesAroundTheCentre()
		{
			var root = Root(Write("images/dotnet_logo.svg", new SKSize(100, 100), foregroundScale: 0.5));

			Assert.Equal(
				"translate(100 100) scale(0.5) translate(-100 -100)",
				root.Elements(Svg + "g").Single().Attribute("transform")?.Value);
		}

		[Fact]
		public void TintIsAppliedWithAFilter()
		{
			var root = Root(Write("images/dotnet_logo.svg", new SKSize(100, 100), tint: SKColor.Parse("#80FF0000")));

			var flood = root.Descendants(Svg + "feFlood").Single();
			Assert.Equal("#ff0000", flood.Attribute("flood-color")?.Value);
			Assert.Equal("0.502", flood.Attribute("flood-opacity")?.Value);
			Assert.Equal("url(#uno-splash-tint)", root.Elements(Svg + "g").Single().Attribute("filter")?.Value);
		}

		[Fact]
		public void DoctypeAndEntitiesAreResolved()
		{
			Directory.CreateDirectory(DestinationDirectory);
			var source = Path.Combine(DestinationDirectory, "src", "entities.svg");
			Directory.CreateDirectory(Path.GetDirectoryName(source)!);
			File.WriteAllText(source, """
				<?xml version="1.0"?>
				<!DOCTYPE svg PUBLIC "-//W3C//DTD SVG 1.1//EN" "http://www.w3.org/Graphics/SVG/1.1/DTD/svg11.dtd" [
					<!ENTITY ns_svg "http://www.w3.org/2000/svg">
					<!ENTITY fill "#00ff00">
				]>
				<svg xmlns="&ns_svg;" width="10" height="10"><rect width="10" height="10" fill="&fill;"/></svg>
				""");

			var output = File.ReadAllText(Write(source));

			Assert.DoesNotContain("DOCTYPE", output);
			Assert.Contains("fill=\"#00ff00\"", output);
		}

		[Fact]
		public void SvgPrefixDeclarationsAreNotUsed()
		{
			// Inkscape declares the SVG namespace twice, as the default one and as svg:
			Directory.CreateDirectory(DestinationDirectory);
			var source = Path.Combine(DestinationDirectory, "src", "inkscape.svg");
			Directory.CreateDirectory(Path.GetDirectoryName(source)!);
			File.WriteAllText(source, """
				<svg width="10" height="10" xmlns="http://www.w3.org/2000/svg" xmlns:svg="http://www.w3.org/2000/svg"><rect width="10" height="10"/></svg>
				""");

			var output = File.ReadAllText(Write(source));

			Assert.DoesNotContain("svg:", output);
			Assert.Contains("<rect", output);
		}

		[Fact]
		public void ViewBoxIsAddedWhenMissing()
		{
			var root = Root(Write("images/appiconfg-red-512.svg"));
			var image = root.Descendants(Svg + "svg").Single();

			Assert.NotNull(image.Attribute("viewBox"));
		}

		[Theory]
		[InlineData("<image href=\"logo.png\" width=\"10\" height=\"10\"/>")]
		[InlineData("<image xmlns:xlink=\"http://www.w3.org/1999/xlink\" xlink:href=\"https://example.com/logo.png\" width=\"10\" height=\"10\"/>")]
		[InlineData("<rect width=\"10\" height=\"10\" style=\"fill:url(pattern.svg#p)\"/>")]
		[InlineData("<style>@import url(fonts.css);</style>")]
		public void ExternalReferencesAreNotWritten(string content)
		{
			Directory.CreateDirectory(DestinationDirectory);
			var source = Path.Combine(DestinationDirectory, "external.svg");
			File.WriteAllText(source, $"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"10\" height=\"10\">{content}</svg>");
			var destination = Path.Combine(DestinationDirectory, "out.svg");

			var reason = SplashSvgWriter.Write(source, null, 1.0, null, destination);

			Assert.NotNull(reason);
			Assert.False(File.Exists(destination));
		}

		[Fact]
		public void LocalReferencesAreWritten()
		{
			Directory.CreateDirectory(DestinationDirectory);
			var source = Path.Combine(DestinationDirectory, "local.svg");
			File.WriteAllText(source, """
				<svg xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink" width="10" height="10">
					<defs><linearGradient id="g"><stop offset="0" stop-color="red"/></linearGradient><rect id="r" width="10" height="10"/></defs>
					<use xlink:href="#r" style="fill:url(#g)"/>
					<image href="data:image/png;base64,iVBORw0KGgo=" width="1" height="1"/>
				</svg>
				""");

			Assert.True(File.Exists(Write(source)));
		}

		// The browser draws the SVG, the PNG pipeline draws with Svg.Skia: the same renderer on both sides
		// shows the geometry, scale and tint match the PNG apps got so far
		[Theory]
		[InlineData("dotnet_logo", "100,100", null, null)]
		[InlineData("camera", "100,100", null, null)]
		[InlineData("camera", "120,60", null, null)]
		[InlineData("dotnet_logo", "100,100", "0.6", null)]
		[InlineData("appiconfg", "200,100", "0.8", "#FF0000")]
		[InlineData("dotnet_bot", null, null, "#80008000")]
		[InlineData("wide", "100,100", null, null)]
		[InlineData("wide", "90,70", "1.3", null)]
		public void RendersLikeTheScale200Png(string name, string? baseSize, string? scale, string? tint)
		{
			var source = name == "wide" ? WideSvg() : $"images/{name}.svg";

			var metadata = new Dictionary<string, string>
			{
				["IsSplashScreen"] = "true",
				["Link"] = "",
			};
			if (baseSize is not null)
			{
				metadata["BaseSize"] = baseSize;
			}
			if (scale is not null)
			{
				metadata["Scale"] = scale;
			}
			if (tint is not null)
			{
				metadata["TintColor"] = tint;
			}

			var task = new ResizetizeImages_v0
			{
				TargetFramework = "wasm",
				PlatformType = "wasm",
				IntermediateOutputPath = DestinationDirectory,
				IntermediateOutputIconPath = DestinationDirectory,
				InputsFile = new[] { "unoimage.inputs", "unosplash.inputs" },
				Images = new ITaskItem[] { new TaskItem(source, metadata) },
				BuildEngine = this,
			};
			Assert.True(task.Execute(), LogErrorEvents.FirstOrDefault()?.Message);

			var info = ResizeImageInfo.Parse(task.Images[0]);
			var svgFile = Write(source, info.BaseSize, info.ForegroundScale, info.TintColor);

			using var png = SKBitmap.Decode(Path.Combine(DestinationDirectory, $"{name}.scale-200.png"));
			using var rendered = Render(svgFile, png.Width, png.Height);

			AssertSimilar(png, rendered);
		}

		static SKBitmap Render(string svgFile, int width, int height)
		{
			using var svg = new SKSvg();
			svg.Load(svgFile);

			Assert.Equal(width, (int)svg.Picture!.CullRect.Width);
			Assert.Equal(height, (int)svg.Picture.CullRect.Height);

			var bitmap = new SKBitmap(width, height);
			using var canvas = new SKCanvas(bitmap);
			canvas.Clear(SKColors.Transparent);
			canvas.DrawPicture(svg.Picture);
			return bitmap;
		}

		// Svg.Skia downscales large images as bitmaps for the PNG, so edges are anti-aliased differently:
		// the geometry is checked with the bounds of what's drawn, the colors with a tolerance
		static void AssertSimilar(SKBitmap expected, SKBitmap actual)
		{
			var expectedBounds = Bounds(expected);
			var actualBounds = Bounds(actual);
			Assert.True(
				Math.Abs(expectedBounds.Left - actualBounds.Left) <= 1 && Math.Abs(expectedBounds.Top - actualBounds.Top) <= 1
				&& Math.Abs(expectedBounds.Right - actualBounds.Right) <= 1 && Math.Abs(expectedBounds.Bottom - actualBounds.Bottom) <= 1,
				$"Drawn in {actualBounds}, the PNG in {expectedBounds}");

			var different = 0;
			for (var y = 0; y < expected.Height; y++)
			{
				for (var x = 0; x < expected.Width; x++)
				{
					var e = expected.GetPixel(x, y);
					var a = actual.GetPixel(x, y);
					if (Math.Abs(e.Red - a.Red) > 32 || Math.Abs(e.Green - a.Green) > 32
						|| Math.Abs(e.Blue - a.Blue) > 32 || Math.Abs(e.Alpha - a.Alpha) > 32)
					{
						different++;
					}
				}
			}

			var ratio = different / ((double)expected.Width * expected.Height);
			Assert.True(ratio < 0.03, $"{ratio:P2} of the pixels differ");
		}

		static SKRectI Bounds(SKBitmap bitmap)
		{
			int left = int.MaxValue, top = int.MaxValue, right = -1, bottom = -1;
			for (var y = 0; y < bitmap.Height; y++)
			{
				for (var x = 0; x < bitmap.Width; x++)
				{
					if (bitmap.GetPixel(x, y).Alpha > 64)
					{
						left = Math.Min(left, x);
						top = Math.Min(top, y);
						right = Math.Max(right, x);
						bottom = Math.Max(bottom, y);
					}
				}
			}

			Assert.True(right >= 0, "Nothing was drawn");
			return new SKRectI(left, top, right, bottom);
		}
	}
}
