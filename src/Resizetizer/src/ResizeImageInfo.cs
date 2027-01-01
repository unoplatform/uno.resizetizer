#nullable enable
using Microsoft.Build.Framework;
using SkiaSharp;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;

namespace Uno.Resizetizer
{
	[DebuggerDisplay("OutputName: {OutputName}, OutputPath: {OutputPath}, IsAppIcon: {IsAppIcon}")]
	internal class ResizeImageInfo
	{
		public string? Alias { get; set; }

		public string? Filename { get; set; }

		public string OutputPath =>
			string.IsNullOrWhiteSpace(Alias)
				? string.IsNullOrWhiteSpace(Filename)
					? Path.GetDirectoryName(ForegroundFilename)
					: Path.GetDirectoryName(Filename)
				: Path.GetDirectoryName(Alias);


		public string OutputName =>
			string.IsNullOrWhiteSpace(Alias)
				? string.IsNullOrWhiteSpace(Filename)
					? Path.GetFileNameWithoutExtension(ForegroundFilename)
					: Path.GetFileNameWithoutExtension(Filename)
				: Path.GetFileNameWithoutExtension(Alias);

		public string OutputExtension =>
			string.IsNullOrWhiteSpace(Alias) || !Path.HasExtension(Alias)
				? string.IsNullOrWhiteSpace(Filename) || !Path.HasExtension(Filename)
					? Path.GetExtension(ForegroundFilename)
					: Path.GetExtension(Filename)
				: Path.GetExtension(Alias);

		public SKSize? BaseSize { get; set; }

		public bool Resize { get; set; } = true;

		public SKColor? TintColor { get; set; }

		public SKColor? Color { get; set; }

		public SKColor? DarkBackgroundColor { get; set; }

		public SKColor? AccentColor { get; set; }

		public SKColor? DarkAccentColor { get; set; }

		public string? DarkFile { get; set; }

		public string? DarkFileOutputName =>
			string.IsNullOrWhiteSpace(DarkFile) ? null : Path.GetFileNameWithoutExtension(DarkFile);

		public bool IsVector => IsVectorFilename(Filename);

		public bool IsAppIcon { get; set; }

		public bool IsSplashScreen { get; set; }

		// The platform whose scale metadata applies, e.g. "uwp" or "android"
		public string? Platform { get; set; }

		public string? ForegroundFilename { get; set; }

		public bool ForegroundIsVector => IsVectorFilename(ForegroundFilename);

		public double ForegroundScale { get; set; } = 1.0;

		// Windows App SDK padding, as the art's share of the canvas's shorter side. The defaults match
		// Visual Studio's asset generator and are multiplied by ForegroundScale.
		public double WinAppSdkAppIconScale { get; set; } = 0.75;

		public double WinAppSdkSmallTileScale { get; set; } = 0.5;

		public double WinAppSdkTileScale { get; set; } = 0.33;

		public double WinAppSdkStoreLogoScale { get; set; } = 1.0;

		public double GetForegroundScale(DpiPath dpi) =>
			ForegroundScale * GetWinAppSdkPadding(dpi);

		// Skia desktop renders the same Windows image set for its .ico; only the Windows App SDK package is padded
		bool IsWinAppSdk => string.Equals(Platform, "uwp", StringComparison.OrdinalIgnoreCase);

		double GetWinAppSdkPadding(DpiPath dpi)
		{
			if (!IsWinAppSdk)
			{
				return 1.0;
			}

			var ratio = dpi.WinAppSdkAssetType switch
			{
				WinAppSdkAssetType.PlatedIcon => WinAppSdkAppIconScale,
				WinAppSdkAssetType.StoreLogo => WinAppSdkStoreLogoScale,
				WinAppSdkAssetType.SmallTile => WinAppSdkSmallTileScale,
				WinAppSdkAssetType.Tile => WinAppSdkTileScale,
				_ => 1.0,
			};

			if (ratio == 1.0 || dpi.Size is not { } size)
			{
				return ratio;
			}

			// Like Visual Studio, whole-pixel margins (rounded to even, as its Math.Round does), so the art's edges stay sharp
			var shortSide = (int)(Math.Min(size.Width, size.Height) * (float)dpi.Scale);
			var margin = Math.Round((shortSide - shortSide * ratio) / 2);
			return (shortSide - 2 * margin) / shortSide;
		}

		private static bool IsVectorFilename(string? filename)
			=> Path.GetExtension(filename)?.Equals(".svg", StringComparison.OrdinalIgnoreCase) ?? false;

		public static ResizeImageInfo Parse(ITaskItem image)
			=> Parse(new[] { image })[0];

		// UnoSplashScreen items use BackgroundColor only; Color is not supported on them
		public static ResizeImageInfo ParseSplashScreen(ITaskItem image, string? platform = null)
			=> Parse(new[] { image }, isSplashScreenItem: true, platform)[0];

		public static List<ResizeImageInfo> Parse(IEnumerable<ITaskItem>? images, string? platform = null)
			=> Parse(images, isSplashScreenItem: false, platform);

		// Without an explicit platform, falls back to the one of the last ResizetizeImages run,
		// which can belong to another project built in the same node
		static List<ResizeImageInfo> Parse(IEnumerable<ITaskItem>? images, bool isSplashScreenItem, string? platform)
		{
			var r = new List<ResizeImageInfo>();

			if (images is null)
			{
				return r;
			}

			foreach (var image in images)
			{
				var info = new ResizeImageInfo { Platform = platform ?? ResizetizeImages_v0.TargetPlatform };

				var fileInfo = new FileInfo(image.GetMetadata("FullPath"));
				if (!fileInfo.Exists)
				{
					throw new FileNotFoundException("Unable to find background file: " + fileInfo.FullName, fileInfo.FullName);
				}

				info.Filename = fileInfo.FullName;

				info.Alias = image.GetMetadata("Link");

				if (string.IsNullOrWhiteSpace(info.Alias))
				{
					var projDirectory = image.GetMetadata("DefiningProjectDirectory");

					if (!string.IsNullOrWhiteSpace(projDirectory))
					{
						info.Alias = fileInfo.FullName.Replace(projDirectory, string.Empty);
					}
				}

				info.BaseSize = Utils.ParseSizeString(image.GetMetadata(nameof(BaseSize)));

				if (bool.TryParse(image.GetMetadata(nameof(Resize)), out var rz))
				{
					info.Resize = rz;
				}
				else if (info.BaseSize == null && !info.IsVector)
				{
					// By default do not resize non-vector images
					info.Resize = false;
				}

				var tintColor = image.GetMetadata(nameof(TintColor));
				info.TintColor = Utils.ParseColorString(tintColor);
				if (info.TintColor is null && !string.IsNullOrEmpty(tintColor))
				{
					throw new InvalidDataException($"Unable to parse color value '{tintColor}' for '{info.Filename}'.");
				}

				var isSplash = isSplashScreenItem || bool.TryParse(image.GetMetadata(nameof(IsSplashScreen)), out var splashFlag) && splashFlag;
				var color = image.GetMetadata(isSplash ? "BackgroundColor" : nameof(Color));
				info.Color = Utils.ParseColorString(color);
				if (info.Color is null && !string.IsNullOrEmpty(color))
				{
					throw new InvalidDataException($"Unable to parse color value '{color}' for '{info.Filename}'.");
				}

				var darkColor = image.GetMetadata(nameof(DarkBackgroundColor));
				info.DarkBackgroundColor = Utils.ParseColorString(darkColor);
				if (info.DarkBackgroundColor is null && !string.IsNullOrEmpty(darkColor))
				{
					throw new InvalidDataException($"Unable to parse color value '{darkColor}' for '{info.Filename}'.");
				}

				var accentColor = image.GetMetadata(nameof(AccentColor));
				info.AccentColor = Utils.ParseColorString(accentColor);
				if (info.AccentColor is null && !string.IsNullOrEmpty(accentColor))
				{
					throw new InvalidDataException($"Unable to parse color value '{accentColor}' for '{info.Filename}'.");
				}

				var darkAccentColor = image.GetMetadata(nameof(DarkAccentColor));
				info.DarkAccentColor = Utils.ParseColorString(darkAccentColor);
				if (info.DarkAccentColor is null && !string.IsNullOrEmpty(darkAccentColor))
				{
					throw new InvalidDataException($"Unable to parse color value '{darkAccentColor}' for '{info.Filename}'.");
				}

				var darkImage = image.GetMetadata(nameof(DarkFile));
				if (!string.IsNullOrEmpty(darkImage))
				{
					var darkImageInfo = new FileInfo(darkImage);
					if (!darkImageInfo.Exists)
					{
						throw new FileNotFoundException("Unable to find dark image file: " + darkImageInfo.FullName, darkImageInfo.FullName);
					}

					info.DarkFile = darkImageInfo.FullName;
				}

				if (bool.TryParse(image.GetMetadata(nameof(IsAppIcon)), out var iai))
				{
					info.IsAppIcon = iai;
				}

				info.IsSplashScreen = isSplash;

				if (float.TryParse(image.GetMetadata(nameof(ForegroundScale)), NumberStyles.Number, CultureInfo.InvariantCulture, out var fsc))
				{
					info.ForegroundScale = fsc;
				}

				if (info.IsSplashScreen)
				{
					SetPlatformForegroundScale(image, "Scale", info);
					ApplyPlatformScale(image, info);
				}

				var fgFile = image.GetMetadata("ForegroundFile");
				if (!string.IsNullOrEmpty(fgFile))
				{
					var fgFileInfo = new FileInfo(fgFile);
					if (!fgFileInfo.Exists)
					{
						throw new FileNotFoundException("Unable to find foreground file: " + fgFileInfo.FullName, fgFileInfo.FullName);
					}

					info.ForegroundFilename = fgFileInfo.FullName;
				}

				if (info.IsAppIcon)
				{
					// make sure the image is a foreground if this is an icon
					if (string.IsNullOrEmpty(info.ForegroundFilename))
					{
						info.ForegroundFilename = info.Filename;
						info.Filename = null;
					}

					ApplyPlatformForegroundScale(image, info);

					info.WinAppSdkAppIconScale = ParsePaddingScale(image, nameof(WinAppSdkAppIconScale), info.WinAppSdkAppIconScale);
					info.WinAppSdkSmallTileScale = ParsePaddingScale(image, nameof(WinAppSdkSmallTileScale), info.WinAppSdkSmallTileScale);
					info.WinAppSdkTileScale = ParsePaddingScale(image, nameof(WinAppSdkTileScale), info.WinAppSdkTileScale);
					info.WinAppSdkStoreLogoScale = ParsePaddingScale(image, nameof(WinAppSdkStoreLogoScale), info.WinAppSdkStoreLogoScale);
				}


				// TODO:
				// - Parse out custom DPI's

				r.Add(info);
			}

			return r;
		}

		static bool TryParseScale(ITaskItem image, string property, out double value) =>
			double.TryParse(image.GetMetadata(property), NumberStyles.Float, CultureInfo.InvariantCulture, out value);

		// A typo would silently fall back to the default, and 0, negative or non-finite values would blank or flip the art
		static double ParsePaddingScale(ITaskItem image, string property, double defaultValue)
		{
			var text = image.GetMetadata(property);
			if (string.IsNullOrWhiteSpace(text))
			{
				return defaultValue;
			}

			if (!TryParseScale(image, property, out var value) || double.IsNaN(value) || double.IsInfinity(value) || value <= 0)
			{
				throw new InvalidDataException($"Unable to parse {property} value '{text}' for '{image.ItemSpec}': it must be a number greater than 0, such as 0.5.");
			}

			return value;
		}

		static void SetPlatformForegroundScale(ITaskItem image, string property, ResizeImageInfo info)
		{
			if (TryParseScale(image, property, out var result))
			{
				info.ForegroundScale = result;
			}
		}

		// Legacy names first, so the new one wins when both are set
		static void ApplyPlatformForegroundScale(ITaskItem image, ResizeImageInfo info)
		{
			switch (info.Platform)
			{
				case "android":
					SetPlatformForegroundScale(image, "AndroidForegroundScale", info);
					break;
				case "ios":
					SetPlatformForegroundScale(image, "IOSForegroundScale", info);
					break;
				case "tvos":
					SetPlatformForegroundScale(image, "TvOSForegroundScale", info);
					break;
				case "uwp":
					SetPlatformForegroundScale(image, "WindowsForegroundScale", info);
					SetPlatformForegroundScale(image, "WinAppSdkForegroundScale", info);
					break;
				case "wasm":
					SetPlatformForegroundScale(image, "WasmForegroundScale", info);
					break;
				//skia
				case "netstandard" or "wpf":
					SetPlatformForegroundScale(image, "SkiaForegroundScale", info);
					SetPlatformForegroundScale(image, "DesktopForegroundScale", info);
					break;
			}
		}


		// Legacy names first, so the new one wins when both are set
		static void ApplyPlatformScale(ITaskItem image, ResizeImageInfo info)
		{
			switch (info.Platform)
			{
				case "android":
					SetPlatformForegroundScale(image, "AndroidScale", info);
					break;
				case "ios":
					SetPlatformForegroundScale(image, "IOSScale", info);
					break;
				case "tvos":
					SetPlatformForegroundScale(image, "TvOSScale", info);
					break;
				case "uwp":
					SetPlatformForegroundScale(image, "WindowsScale", info);
					SetPlatformForegroundScale(image, "WinAppSdkScale", info);
					break;
				case "wasm":
					SetPlatformForegroundScale(image, "WasmScale", info);
					break;
				//skia
				case "netstandard" or "wpf":
					SetPlatformForegroundScale(image, "SkiaScale", info);
					SetPlatformForegroundScale(image, "DesktopScale", info);
					break;
			}
		}
	}
}
