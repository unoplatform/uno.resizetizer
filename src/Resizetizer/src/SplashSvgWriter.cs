#nullable enable
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using SkiaSharp;

namespace Uno.Resizetizer;

/// <summary>
/// Writes a splash screen SVG that a browser can show as is, laid out like the scale-200 PNG
/// the image pipeline renders from it: same canvas, fit, ForegroundScale and tint, on a transparent background.
/// </summary>
internal static class SplashSvgWriter
{
	static readonly XNamespace Svg = "http://www.w3.org/2000/svg";
	static readonly XNamespace XLink = "http://www.w3.org/1999/xlink";

	// The loader shows splashScreenImage at its natural size, which is the scale-200 PNG's pixel size
	static readonly DpiPath Scale200 = new("", 2.0m);

	static readonly Regex CssUrl = new(@"url\(\s*['""]?\s*(?<url>[^'"")\s]*)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
	static readonly Regex CssImport = new(@"@import", RegexOptions.IgnoreCase | RegexOptions.Compiled);

	/// <returns>Why the SVG can't be shown as is, or null once it is written.</returns>
	public static string? Write(string source, SKSize? baseSize, double foregroundScale, SKColor? tint, string destination)
	{
		XDocument document;
		try
		{
			document = Load(source);
		}
		catch (XmlException e)
		{
			return $"it can't be read as XML ({e.Message})";
		}

		var image = document.Root;
		if (image is null || image.Name != Svg + "svg")
		{
			return "its root element is not an SVG <svg> element";
		}

		if (FindExternalReference(image) is { } reference)
		{
			// A browser doesn't load anything an SVG shown as an image refers to
			return $"it refers to '{reference}', which a browser doesn't load for an SVG shown as an image";
		}

		SKSize originalSize;
		SKSizeI canvas;
		float ratio;
		using (var tools = new SkiaSharpSvgTools(source, baseSize, null, null, null))
		{
			originalSize = tools.GetOriginalSize();
			if (originalSize.Width <= 0 || originalSize.Height <= 0)
			{
				return "its size can't be determined";
			}

			// Like SkiaSharpTools.Resize: the canvas is the image fitted in BaseSize, not BaseSize itself
			(canvas, ratio) = tools.GetScaledSize(originalSize, Scale200);
		}

		var width = originalSize.Width * ratio;
		var height = originalSize.Height * ratio;
		var x = (canvas.Width - width) / 2;
		var y = (canvas.Height - height) / 2;

		// Design tools also declare the SVG namespace as svg:, which would then prefix the image's elements
		image.Attributes()
			.Where(a => a.IsNamespaceDeclaration && a.Name.Namespace != XNamespace.None && a.Value == Svg.NamespaceName)
			.Remove();

		if (image.Attribute("viewBox") is null)
		{
			image.SetAttributeValue("viewBox", $"0 0 {Format(originalSize.Width)} {Format(originalSize.Height)}");
		}

		image.SetAttributeValue("x", Format(x));
		image.SetAttributeValue("y", Format(y));
		image.SetAttributeValue("width", Format(width));
		image.SetAttributeValue("height", Format(height));

		XElement content = image;
		if (foregroundScale != 1.0)
		{
			var centerX = Format(x + width / 2);
			var centerY = Format(y + height / 2);
			content = new XElement(Svg + "g",
				new XAttribute("transform", $"translate({centerX} {centerY}) scale({Format(foregroundScale)}) translate(-{centerX} -{centerY})"),
				content);
		}

		var root = new XElement(Svg + "svg",
			new XAttribute("xmlns", Svg.NamespaceName),
			new XAttribute("width", Format(canvas.Width)),
			new XAttribute("height", Format(canvas.Height)),
			new XAttribute("viewBox", $"0 0 {Format(canvas.Width)} {Format(canvas.Height)}"));

		if (tint is { } color)
		{
			// Like the PNG's SrcIn color filter: the tint, with the image's alpha
			root.Add(new XElement(Svg + "defs",
				new XElement(Svg + "filter",
					new XAttribute("id", "uno-splash-tint"),
					new XAttribute("filterUnits", "userSpaceOnUse"),
					new XAttribute("x", "0"),
					new XAttribute("y", "0"),
					new XAttribute("width", Format(canvas.Width)),
					new XAttribute("height", Format(canvas.Height)),
					new XAttribute("color-interpolation-filters", "sRGB"),
					new XElement(Svg + "feFlood",
						new XAttribute("flood-color", Utils.SkiaColorWithoutAlpha(color)),
						new XAttribute("flood-opacity", Format(color.Alpha / 255.0))),
					new XElement(Svg + "feComposite",
						new XAttribute("in2", "SourceGraphic"),
						new XAttribute("operator", "in")))));

			content = new XElement(Svg + "g", new XAttribute("filter", "url(#uno-splash-tint)"), content);
		}

		root.Add(content);

		var settings = new XmlWriterSettings
		{
			OmitXmlDeclaration = true,
			Encoding = new UTF8Encoding(false),
		};

		Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
		using var output = new MemoryStream();
		using (var writer = XmlWriter.Create(output, settings))
		{
			root.Save(writer);
		}

		FileHelper.WriteBytesIfChanged(destination, output.ToArray());
		return null;
	}

	static XDocument Load(string source)
	{
		var settings = new XmlReaderSettings
		{
			// Expands the entities that design tools declare in an internal DTD, without fetching anything
			DtdProcessing = DtdProcessing.Parse,
			XmlResolver = null,
			MaxCharactersFromEntities = 1024 * 1024,
		};

		using var reader = XmlReader.Create(source, settings);
		return XDocument.Load(reader, LoadOptions.PreserveWhitespace);
	}

	static string? FindExternalReference(XElement image)
	{
		foreach (var element in image.DescendantsAndSelf())
		{
			foreach (var attribute in element.Attributes())
			{
				if (attribute.IsNamespaceDeclaration)
				{
					continue;
				}

				var isHref = attribute.Name == "href" || attribute.Name == XLink + "href";
				if (isHref && !IsLocal(attribute.Value))
				{
					return attribute.Value;
				}

				if (FindExternalCss(attribute.Value) is { } url)
				{
					return url;
				}
			}

			if (element.Name == Svg + "style" && FindExternalCss(element.Value) is { } styleUrl)
			{
				return styleUrl;
			}
		}

		return null;
	}

	static string? FindExternalCss(string css)
	{
		if (CssImport.IsMatch(css))
		{
			return "@import";
		}

		return CssUrl.Matches(css)
			.Cast<Match>()
			.Select(m => m.Groups["url"].Value)
			.FirstOrDefault(url => !IsLocal(url));
	}

	static bool IsLocal(string url)
	{
		url = url.Trim();
		return url.Length == 0
			|| url.StartsWith("#", StringComparison.Ordinal)
			|| url.StartsWith("data:", StringComparison.OrdinalIgnoreCase);
	}

	static string Format(double value) =>
		Math.Round(value, 3).ToString("0.###", CultureInfo.InvariantCulture);
}
