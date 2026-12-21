#nullable enable
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Build.Framework;
using Microsoft.Build.Utilities;

namespace Uno.Resizetizer
{
	/// <summary>
	/// Draws the splash screen image the way ResizetizeImages does for the UnoImage it makes from it, for the
	/// platforms where a splash generator has to write theme-specific copies itself.
	/// </summary>
	internal class SplashScreenImage
	{
		readonly ILogger _logger;
		SkiaSharpTools? _tools;

		SplashScreenImage(ResizeImageInfo info, ILogger logger)
		{
			Info = info;
			_logger = logger;
		}

		public ResizeImageInfo Info { get; }

		public SkiaSharpTools Tools =>
			_tools ??= SkiaSharpTools.Create(Info.IsVector, Info.Filename, Info.BaseSize, Info.Color, Info.TintColor, _logger);

		public static SplashScreenImage Light(ITaskItem splash, string platformScale, ILogger logger) =>
			Create(splash, splash.GetMetadata("FullPath"), splash.GetMetadata("BackgroundColor"), platformScale, logger);

		/// <summary>
		/// The dark image is <c>DarkFile</c> (or the main image) on <c>DarkBackgroundColor</c> (or <c>BackgroundColor</c>),
		/// or null when neither is set.
		/// </summary>
		public static SplashScreenImage? Dark(ITaskItem splash, ResizeImageInfo info, string platformScale, ILogger logger)
		{
			if (info.DarkFile is null && info.DarkBackgroundColor is null)
			{
				return null;
			}

			var background = info.DarkBackgroundColor is null ? splash.GetMetadata("BackgroundColor") : splash.GetMetadata("DarkBackgroundColor");

			return Create(splash, info.DarkFile ?? info.Filename!, background, platformScale, logger);
		}

		static SplashScreenImage Create(ITaskItem splash, string file, string backgroundColor, string platformScale, ILogger logger)
		{
			var item = new TaskItem(splash) { ItemSpec = file };
			item.SetMetadata("BackgroundColor", backgroundColor);
			item.SetMetadata("IsSplashScreen", "True");

			// The platform scale is resolved here, ResizeImageInfo only knows the platform once ResizetizeImages ran in this process
			if (splash.GetMetadata(platformScale) is { Length: > 0 } scale)
			{
				item.SetMetadata("Scale", scale);
			}

			return new SplashScreenImage(ResizeImageInfo.ParseSplashScreen(item), logger);
		}

		/// <summary>
		/// The scales the image is written at: an image that is not resized is only used at its original size.
		/// </summary>
		public IEnumerable<decimal> GetScales(IEnumerable<decimal> scales) =>
			Info.Resize ? scales : scales.Where(s => s == 1.0m).Take(1);

		public void Write(decimal scale, string destination)
		{
			Directory.CreateDirectory(Path.GetDirectoryName(destination)!);

			// Other bitmap formats are drawn at their size, the destination is a PNG
			if (!Info.Resize && !Info.IsVector && string.Equals(Path.GetExtension(Info.Filename), ".png", System.StringComparison.OrdinalIgnoreCase))
			{
				FileHelper.WriteBytesIfChanged(destination, File.ReadAllBytes(Info.Filename!));
				return;
			}

			Tools.Resize(new DpiPath(string.Empty, scale), destination, Info.ForegroundScale);
		}

		/// <summary>
		/// Removes the files of <paramref name="directory"/> other than <paramref name="keep"/>, and the directory once empty.
		/// </summary>
		public static void DeleteStaleFiles(string directory, IEnumerable<string> keep, TaskLoggingHelper log)
		{
			if (!Directory.Exists(directory))
			{
				return;
			}

			var kept = new HashSet<string>(keep.Select(Path.GetFullPath), System.StringComparer.OrdinalIgnoreCase);
			foreach (var file in Directory.GetFiles(directory, "*", SearchOption.AllDirectories))
			{
				if (!kept.Contains(Path.GetFullPath(file)))
				{
					log.LogMessage(MessageImportance.Low, $"Deleting stale {file}");
					File.Delete(file);
				}
			}

			foreach (var subdirectory in Directory.GetDirectories(directory, "*", SearchOption.AllDirectories).OrderByDescending(d => d.Length))
			{
				if (!Directory.EnumerateFileSystemEntries(subdirectory).Any())
				{
					Directory.Delete(subdirectory);
				}
			}

			if (!Directory.EnumerateFileSystemEntries(directory).Any())
			{
				Directory.Delete(directory);
			}
		}
	}
}
