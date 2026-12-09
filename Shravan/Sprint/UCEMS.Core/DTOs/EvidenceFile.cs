namespace UCEMS.Core.DTOs;

/// <summary>
/// An evidence file opened from private storage. The caller must dispose <see cref="Content"/>.
/// </summary>
/// <param name="Content">File content stream.</param>
/// <param name="FileName">Original file name, without the submission id or folders.</param>
public sealed record EvidenceFile(Stream Content, string FileName);
