#nullable enable
using System;
using System.IO;
using System.Linq;
using SkiaSharp;
using Xunit;

namespace Uno.Resizetizer.Tests
{
	// https://github.com/unoplatform/uno.resizetizer/issues/420
	public class WinAppSdkAssetPaddingTests : BaseTest
	{
		readonly TestLogger Logger = new();

		// Art box / canvas shorter side, as Visual Studio's asset generator pads them
		public static TheoryData<string, double> DefaultRatios => new()
		{
			{ "Logo.scale-100", 0.75 },
			{ "Logo.scale-200", 0.75 },
			{ "Logo.scale-400", 0.75 },
			{ "Logo.targetsize-48", 0.75 },
			{ "Logo.targetsize-256", 0.75 },
			{ "Logo.altform-unplated_targetsize-48", 1.0 },
			{ "Logo.altform-unplated_targetsize-256", 1.0 },
			{ "Logo.altform-lightunplated_targetsize-48", 1.0 },
			{ "Logo.altform-lightunplated_targetsize-256", 1.0 },
			{ "StoreLogo.scale-100", 1.0 },
			{ "StoreLogo.scale-400", 1.0 },
			{ "SmallTile.scale-100", 0.5 },
			{ "SmallTile.scale-400", 0.5 },
			{ "MediumTile.scale-100", 0.33 },
			{ "MediumTile.scale-400", 0.33 },
			{ "WideTile.scale-100", 0.33 },
			{ "WideTile.scale-400", 0.33 },
			{ "LargeTile.scale-100", 0.33 },
			{ "LargeTile.scale-400", 0.33 },
		};

		[Theory]
		[MemberData(nameof(DefaultRatios))]
		public void DefaultRatioMatchesVisualStudio(string asset, double expected)
		{
			var info = CreateInfo();

			AssertArtRatio(Render(info, GetDpi(asset)), expected);
		}

		// The art box Visual Studio 18's asset generator draws a square source in, with "Apply recommended padding"
		// (UwpManifestImageSetTargetTreeFactory's fractions, applied by ImageSet's SizeConstraint, which rounds
		// each margin to whole pixels). Measured by running that code on a solid square.
		[Theory]
		[InlineData("Logo.scale-100", 32)]
		[InlineData("Logo.scale-200", 66)]
		[InlineData("Logo.scale-400", 132)]
		[InlineData("Logo.targetsize-16", 12)]
		[InlineData("Logo.targetsize-48", 36)]
		[InlineData("Logo.targetsize-256", 192)]
		[InlineData("Logo.altform-unplated_targetsize-48", 48)]
		[InlineData("Logo.altform-lightunplated_targetsize-256", 256)]
		[InlineData("StoreLogo.scale-100", 50)]
		[InlineData("StoreLogo.scale-400", 200)]
		[InlineData("SmallTile.scale-100", 35)]
		[InlineData("SmallTile.scale-200", 70)]
		[InlineData("SmallTile.scale-400", 142)]
		[InlineData("MediumTile.scale-100", 50)]
		[InlineData("MediumTile.scale-400", 198)]
		[InlineData("WideTile.scale-100", 50)]
		[InlineData("WideTile.scale-200", 100)]
		[InlineData("WideTile.scale-400", 198)]
		[InlineData("LargeTile.scale-100", 102)]
		[InlineData("LargeTile.scale-400", 410)]
		public void MatchesVisualStudioOutput(string asset, int visualStudioArtSize)
		{
			var size = ArtSize(Render(CreateInfo(), GetDpi(asset)));

			Assert.Equal(new SKSizeI(visualStudioArtSize, visualStudioArtSize), size);
		}

		[Theory]
		[InlineData("Logo.scale-200", 0.75 * 0.8)]
		[InlineData("Logo.targetsize-256", 0.75 * 0.8)]
		[InlineData("Logo.altform-unplated_targetsize-256", 0.8)]
		[InlineData("StoreLogo.scale-200", 0.8)]
		[InlineData("SmallTile.scale-200", 0.5 * 0.8)]
		[InlineData("MediumTile.scale-200", 0.33 * 0.8)]
		[InlineData("WideTile.scale-200", 0.33 * 0.8)]
		[InlineData("LargeTile.scale-200", 0.33 * 0.8)]
		public void RatioIsMultipliedByForegroundScale(string asset, double expected)
		{
			var info = CreateInfo();
			info.ForegroundScale = 0.8;

			AssertArtRatio(Render(info, GetDpi(asset)), expected);
		}

		[Theory]
		[InlineData(nameof(ResizeImageInfo.WinAppSdkAppIconScale), "Logo.scale-200", 0.6)]
		[InlineData(nameof(ResizeImageInfo.WinAppSdkAppIconScale), "Logo.targetsize-256", 0.6)]
		[InlineData(nameof(ResizeImageInfo.WinAppSdkSmallTileScale), "SmallTile.scale-200", 0.4)]
		[InlineData(nameof(ResizeImageInfo.WinAppSdkTileScale), "MediumTile.scale-200", 0.5)]
		[InlineData(nameof(ResizeImageInfo.WinAppSdkTileScale), "WideTile.scale-200", 0.5)]
		[InlineData(nameof(ResizeImageInfo.WinAppSdkTileScale), "LargeTile.scale-200", 0.5)]
		[InlineData(nameof(ResizeImageInfo.WinAppSdkStoreLogoScale), "StoreLogo.scale-200", 0.8)]
		public void RatioCanBeOverridden(string property, string asset, double value)
		{
			var info = CreateInfo();
			typeof(ResizeImageInfo).GetProperty(property)!.SetValue(info, value);

			AssertArtRatio(Render(info, GetDpi(asset)), value);
		}

		[Theory]
		[InlineData("Logo.scale-200", 1.0)]
		[InlineData("Logo.altform-unplated_targetsize-256", 1.0)]
		[InlineData("StoreLogo.scale-200", 1.0)]
		[InlineData("SmallTile.scale-200", 0.5)]
		[InlineData("MediumTile.scale-200", 0.33)]
		public void OverrideOnlyAffectsItsOwnAssets(string asset, double expected)
		{
			var info = CreateInfo();
			info.WinAppSdkAppIconScale = 1.0;

			AssertArtRatio(Render(info, GetDpi(asset)), expected);
		}

		[Theory]
		[InlineData(null, "full_square.svg")]
		[InlineData("appicon.svg", "appiconfg.svg")]
		[InlineData("dotnet_background.svg", "dotnet_logo.svg")]
		public void AllOverridesAtOneReproducePreviousOutput(string? background, string foreground)
		{
			var info = CreateInfo(background, foreground);
			info.WinAppSdkAppIconScale = 1.0;
			info.WinAppSdkSmallTileScale = 1.0;
			info.WinAppSdkTileScale = 1.0;
			info.WinAppSdkStoreLogoScale = 1.0;

			foreach (var dpi in DpiPath.Windows.AppIcon)
			{
				Assert.True(
					Render(info, dpi).SequenceEqual(Render(info, WithoutAssetType(dpi))),
					$"{dpi.FileSuffix} differs from the unpadded output");
			}
		}

		[Theory]
		[InlineData(null, "full_square.svg")]
		[InlineData("appicon.svg", "appiconfg.svg")]
		public void UnplatedIconsAndStoreLogoAreUnchangedByDefault(string? background, string foreground)
		{
			var info = CreateInfo(background, foreground);

			var unpadded = DpiPath.Windows.AppIcon
				.Where(d => d.FileSuffix.Contains("unplated") || d.NameSuffix == "StoreLogo");

			foreach (var dpi in unpadded)
			{
				Assert.True(
					Render(info, dpi).SequenceEqual(Render(info, WithoutAssetType(dpi))),
					$"{dpi.FileSuffix} differs from the unpadded output");
			}
		}

		[Fact]
		public void BackgroundColorStillFillsTheTile()
		{
			var info = CreateInfo();
			info.Color = SKColors.Blue;

			using var bitmap = SKBitmap.Decode(Render(info, GetDpi("MediumTile.scale-100")));

			Assert.Equal(SKColors.Blue, bitmap.GetPixel(0, 0));
			Assert.Equal(SKColors.Blue, bitmap.GetPixel(bitmap.Width - 1, bitmap.Height - 1));
			Assert.Equal(SKColors.Red, bitmap.GetPixel(bitmap.Width / 2, bitmap.Height / 2));
		}

		[Fact]
		public void BackgroundFileStillFillsTheTile()
		{
			var info = CreateInfo("full_square.svg", "full_square.svg");
			info.WinAppSdkTileScale = 0.0001;

			using var bitmap = SKBitmap.Decode(Render(info, GetDpi("MediumTile.scale-100")));

			Assert.Equal(SKColors.Red, bitmap.GetPixel(0, 0));
			Assert.Equal(SKColors.Red, bitmap.GetPixel(bitmap.Width - 1, bitmap.Height - 1));
		}

		[Fact]
		public void SplashScreenAndIcoAreNotPadded()
		{
			var info = CreateInfo();
			info.ForegroundScale = 0.9;

			Assert.Equal(0.9, info.GetForegroundScale(DpiPath.Windows.SplashScreen[0]));
			Assert.Equal(0.9, info.GetForegroundScale(new DpiPath("icon", 1.0m, size: new SKSize(64, 64))));
		}

		[Theory]
		[InlineData("wpf")]
		[InlineData("netstandard")]
		[InlineData(null)]
		public void OnlyWinAppSdkImagesArePadded(string? platform)
		{
			var info = CreateInfo();
			info.Platform = platform;

			Assert.Equal(1.0, info.GetForegroundScale(GetDpi("MediumTile.scale-100")));
			Assert.Equal(1.0, info.GetForegroundScale(GetDpi("Logo.scale-100")));
			Assert.NotEqual(1.0, CreateInfo().GetForegroundScale(GetDpi("MediumTile.scale-100")));
		}

		[Fact]
		public void DesktopIconIsNotPaddedEndToEnd()
		{
			var info = CreateInfo();
			info.Platform = "wpf";

			AssertArtRatio(Render(info, GetDpi("MediumTile.scale-100")), 1.0);
		}

		static DpiPath GetDpi(string asset) =>
			DpiPath.Windows.AppIcon.Single(d => d.FileSuffix == asset);

		static DpiPath WithoutAssetType(DpiPath dpi) =>
			new(dpi.Path, dpi.Scale, dpi.NameSuffix, dpi.ScaleSuffix, dpi.Size);

		static ResizeImageInfo CreateInfo(string? background = null, string foreground = "full_square.svg") =>
			new()
			{
				Filename = background is null ? null : "images/" + background,
				ForegroundFilename = "images/" + foreground,
				IsAppIcon = true,
				Platform = "uwp",
			};

		byte[] Render(ResizeImageInfo info, DpiPath dpi)
		{
			var destination = Path.Combine(DestinationDirectory, Path.GetRandomFileName() + ".png");
			new SkiaSharpAppIconTools(info, Logger).Resize(dpi, destination);
			return File.ReadAllBytes(destination);
		}

		static SKSizeI ArtSize(byte[] png)
		{
			using var bitmap = SKBitmap.Decode(png);
			var (minX, minY, maxX, maxY) = ArtBounds(bitmap);
			return new SKSizeI(maxX - minX + 1, maxY - minY + 1);
		}

		static (int MinX, int MinY, int MaxX, int MaxY) ArtBounds(SKBitmap bitmap)
		{
			int minX = int.MaxValue, minY = int.MaxValue, maxX = -1, maxY = -1;
			for (var y = 0; y < bitmap.Height; y++)
			{
				for (var x = 0; x < bitmap.Width; x++)
				{
					if (bitmap.GetPixel(x, y).Alpha > 127)
					{
						minX = Math.Min(minX, x);
						minY = Math.Min(minY, y);
						maxX = Math.Max(maxX, x);
						maxY = Math.Max(maxY, y);
					}
				}
			}

			Assert.True(maxX >= 0, "The image has no visible art");
			return (minX, minY, maxX, maxY);
		}

		internal static void AssertArtRatio(byte[] png, double expected)
		{
			using var bitmap = SKBitmap.Decode(png);
			var (minX, minY, maxX, maxY) = ArtBounds(bitmap);

			var shortSide = Math.Min(bitmap.Width, bitmap.Height);
			var artWidth = maxX - minX + 1;
			var artHeight = maxY - minY + 1;
			var tolerance = 2.0 / shortSide;

			Assert.InRange(artWidth / (double)shortSide, expected - tolerance, expected + tolerance);
			Assert.InRange(artHeight / (double)shortSide, expected - tolerance, expected + tolerance);

			// centered on the canvas
			Assert.InRange((minX + maxX + 1) / 2.0, bitmap.Width / 2.0 - 1.5, bitmap.Width / 2.0 + 1.5);
			Assert.InRange((minY + maxY + 1) / 2.0, bitmap.Height / 2.0 - 1.5, bitmap.Height / 2.0 + 1.5);
		}
	}
}
