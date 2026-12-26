using BragaDesk.API.Common;
using BragaDesk.Application.Features.Import;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BragaDesk.API.Controllers;

/// <summary>Spreadsheet import (.xlsx, .csv): look into the file if you like, preview it, then confirm the same file with the same choices.</summary>
[ApiController]
[Authorize]
[Route("api/v1/import/companies")]
public sealed class ImportController(IMediator mediator) : ControllerBase
{
    /// <summary>POST /api/v1/import/companies/columns (multipart: file, sheet) — its sheets and columns, and what each may become. Saves nothing.</summary>
    [HttpPost("columns")]
    public async Task<IActionResult> Columns(IFormFile? file, [FromForm] string? sheet, CancellationToken ct) =>
        (await mediator.Send(new InspectImportFileQuery(await UploadedFile.ReadAsync(file, ct), sheet), ct)).ToActionResult(this);

    /// <summary>POST /api/v1/import/companies/preview (multipart: file; optional extraTag, sheet, mapping) — saves nothing.</summary>
    [HttpPost("preview")]
    public async Task<IActionResult> Preview(IFormFile? file, [FromForm] ImportChoices choices, CancellationToken ct) =>
        (await mediator.Send(new PreviewCompanyImportQuery(await UploadedFile.ReadAsync(file, ct), choices), ct)).ToActionResult(this);

    /// <summary>POST /api/v1/import/companies/confirm (multipart: as the preview, and fileHash) — 409 file_changed when it is not the previewed file.</summary>
    [HttpPost("confirm")]
    public async Task<IActionResult> Confirm(IFormFile? file, [FromForm] ImportChoices choices, [FromForm] string? fileHash, CancellationToken ct) =>
        (await mediator.Send(new ConfirmCompanyImportCommand(await UploadedFile.ReadAsync(file, ct), choices, fileHash), ct)).ToActionResult(this);

    /// <summary>POST /api/v1/import/companies/errors (multipart: as the preview) — a .csv of the rows with errors. Saves nothing.</summary>
    [HttpPost("errors")]
    public async Task<IActionResult> Errors(IFormFile? file, [FromForm] ImportChoices choices, CancellationToken ct) =>
        (await mediator.Send(new GetImportErrorsQuery(await UploadedFile.ReadAsync(file, ct), choices), ct)).ToFileResult(this);
}
