using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using SkiaSharp;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Uno.Resizetizer.Tests")]

namespace Uno.Resizetizer
{
	internal class Utils
	{
		// Mirrors the identifier rules of the Android resource compiler, which is the only
		// consumer that turns the file name into a symbol (R.<type>.<name>). Uppercase, a
		// leading or trailing underscore and single-character names are all accepted by aapt2.
		static readonly Regex rxResourceFilenameValidation
			= new Regex(@"^(?=.*[a-zA-Z0-9])[a-zA-Z_][a-zA-Z0-9_]*$", RegexOptions.Singleline | RegexOptions.Compiled);

		// Names that are legal on disk but unusable downstream: Java keywords collide with the
		// generated R field (aapt2 fails with "invalid symbol name"), and the Win32 device stems
		// cannot be opened as files on Windows.
		static readonly HashSet<string> reservedResourceNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
		{
			"con", "prn", "aux", "nul",
			"com1", "com2", "com3", "com4", "com5", "com6", "com7", "com8", "com9",
			"lpt1", "lpt2", "lpt3", "lpt4", "lpt5", "lpt6", "lpt7", "lpt8", "lpt9",

			"abstract", "assert", "boolean", "break", "byte", "case", "catch", "char", "class",
			"const", "continue", "default", "do", "double", "else", "enum", "extends", "false",
			"final", "finally", "float", "for", "goto", "if", "implements", "import", "instanceof",
			"int", "interface", "long", "native", "new", "null", "package", "private", "protected",
			"public", "return", "short", "static", "strictfp", "super", "switch", "synchronized",
			"this", "throw", "throws", "transient", "true", "try", "void", "volatile", "while",
		};

		public static bool IsValidResourceFilename(string filename)
		{
			var name = Path.GetFileNameWithoutExtension(filename);

			return !string.IsNullOrEmpty(name)
				&& rxResourceFilenameValidation.IsMatch(name)
				&& !reservedResourceNames.Contains(name);
		}

		/// <summary>
		/// Lowercases a name that will be referenced as an Android resource id.
		/// </summary>
		/// <remarks>
		/// Assets that reach aapt2 through @(AndroidResource) are lowercased by the .NET Android
		/// SDK (AndroidComputeResPaths, LowercaseFilenames="True"), so anything Resizetizer writes
		/// that references them - or that reaches aapt2 verbatim through @(LibraryResourceDirectories)
		/// - has to be lowercased the same way or the two spellings become distinct resources.
		/// </remarks>
		public static string ToAndroidResourceName(string outputName)
			=> outputName?.ToLowerInvariant();

		/// <summary>
		/// Gets the drawable name Uno retargets a generated PNG under on Android.
		/// </summary>
		/// <remarks>
		/// Mirrors Uno's AndroidResourceNameEncoder, which folds the extension into the name
		/// since Uno 7 (<c>splash_screen.png</c> becomes <c>@drawable/splash_screen_png</c>).
		/// </remarks>
		public static string ToAndroidDrawableName(string outputName)
		{
			var name = Regex.Replace(outputName + "_png", "[^a-zA-Z0-9_]", "_");

			if (char.IsDigit(name[0]))
			{
				name = "__" + name;
			}

			return ToAndroidResourceName(name);
		}

		public static SKColor? ParseColorString(string tint)
		{
			if (string.IsNullOrEmpty(tint))
			{
				return null;
			}

			if (SKColor.TryParse(tint, out var color))
			{
				return color;
			}

			if (ColorTable.TryGetNamedColor(tint, out color))
			{
				return color;
			}

			return null;
		}

		public static SKSize? ParseSizeString(string size)
		{
			if (string.IsNullOrEmpty(size))
			{
				return null;
			}

			var parts = size.Split(new char[] { ',', ';' }, 2);

			if (parts.Length > 0 && int.TryParse(parts[0], out var width))
			{
				if (parts.Length > 1 && int.TryParse(parts[1], out var height))
				{
					return new SKSize(width, height);
				}
				else
				{
					return new SKSize(width, width);
				}
			}

			return null;
		}

		public static ResizedImageInfo GenerateIcoFile(string intermediateOutputPath, ILogger logger, ResizeImageInfo info, string iconName = null, Func<string, bool> isUpToDate = null)
		{
			string destinationFolder = intermediateOutputPath;
			
			string fileName = iconName is null ? Path.GetFileNameWithoutExtension(info.OutputName) : iconName;
			string destination = Path.Combine(destinationFolder, $"{fileName}.ico");
			Directory.CreateDirectory(destinationFolder);

			logger.Log($"Generating ICO: {destination}");

			var dpi = new DpiPath(fileName, 1.0m, size: new SKSize(64, 64));

			bool upToDate = isUpToDate is not null
				? isUpToDate(destination)
				: IsIcoSourceUpToDate(info, destination);
			if (upToDate)
			{
				logger.Log($"Skipping `{info.Filename ?? info.ForegroundFilename}` => `{destination}` file is up to date.");
				return new ResizedImageInfo { Dpi = dpi, Filename = destination };
			}

			var tools = new SkiaSharpAppIconTools(info, logger);

			MemoryStream memoryStream = new MemoryStream();
			tools.Resize(dpi, destination, () => memoryStream);
			memoryStream.Position = 0;

			int numberOfImages = 1;
			using BinaryWriter writer = new BinaryWriter(File.Create(destination));
			writer.Write((short)0x0); // Reserved. Must always be 0.
			writer.Write((short)0x1); // Specifies image type: 1 for icon (.ICO) image
			writer.Write((short)numberOfImages); // Specifies number of images in the file.

			writer.Write((byte)dpi.Size.Value.Width);
			writer.Write((byte)dpi.Size.Value.Height);
			writer.Write((byte)0x0); // Specifies number of colors in the color palette
			writer.Write((byte)0x0); // Reserved. Should be 0
			writer.Write((short)0x1); // Specifies color planes. Should be 0 or 1
			writer.Write((short)0x8); // Specifies bits per pixel.
			writer.Write((int)memoryStream.Length); // Specifies the size of the image's data in bytes

			int offset = 6 + (16 * numberOfImages); // + length of previous images
			writer.Write(offset); // Specifies the offset of BMP or PNG data from the beginning of the ICO/CUR file

			// write png data for each image
			memoryStream.CopyTo(writer.BaseStream);
			writer.Flush();

			return new ResizedImageInfo { Dpi = dpi, Filename = destination };
		}

		public static string SkiaColorWithoutAlpha(SKColor? skColor)
		{
			var result = skColor?.ToString() ?? "transparent";
			if (!result.StartsWith("#"))
			{
				return result;
			}

			// Getting everything after '#ff'
			result = result.Substring(3);
			return "#" + result;
		}

		static bool IsIcoSourceUpToDate(ResizeImageInfo info, string destination)
		{
			var (destinationExists, destinationModified) = FileExists(destination);
			if (!destinationExists)
			{
				return false;
			}

			var hasSource = false;
			foreach (var source in new[] { info.Filename, info.ForegroundFilename })
			{
				if (string.IsNullOrEmpty(source))
				{
					continue;
				}

				hasSource = true;
				var (sourceExists, sourceModified) = FileExists(source);
				if (!sourceExists || sourceModified > destinationModified)
				{
					return false;
				}
			}

			return hasSource;
		}

		public static (bool Exists, DateTime Modified) FileExists(string path)
		{
			var exists = File.Exists(path);
			var modified = exists ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue;
			return (exists, modified);
		}
	}
}
