using BragaDesk.Application.Features.Import;

namespace BragaDesk.API.Common;

public static class UploadedFile
{
    /// <summary>Reads an uploaded file for the import. One over the size limit is not read; the handler refuses it by its length.</summary>
    public static async Task<ImportFile?> ReadAsync(IFormFile? file, CancellationToken cancellationToken)
    {
        if (file is null)
        {
            return null;
        }

        if (file.Length > ImportLimits.MaxFileBytes)
        {
            return new ImportFile(file.FileName, file.Length, []);
        }

        using var content = new MemoryStream((int)file.Length);
        await file.CopyToAsync(content, cancellationToken);
        return new ImportFile(file.FileName, file.Length, content.ToArray());
    }
}
