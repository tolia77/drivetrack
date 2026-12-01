using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Security.Claims;
using System.Text.Encodings.Web;
using DriveTrack.Application.Abstractions.Persistence;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using DriveTrack.Domain.Clients;
using DriveTrack.Domain.Deliveries;
using DriveTrack.Domain.Reviews;
using DriveTrack.Web.Api.Envelope;
using FluentValidation;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

// Disambiguates from System.ComponentModel.DataAnnotations.ValidationException ([Required] needs that namespace).
using ValidationException = DriveTrack.Application.Common.Errors.ValidationException;

namespace DriveTrack.Integration.Tests.Support;

[ApiController]
[Route("api/probe")]
public sealed class ProbeController : ControllerBase
{
    [HttpGet("success")]
    public ProbePayload Success() => new("ok", 42);

    [HttpGet("enum")]
    public ProbeStatusPayload Enumeration() => new(DeliveryStatus.InTransit);

    [HttpGet("mvc-not-found")]
    public IActionResult MvcNotFound() => NotFound();

    [HttpGet("mvc-conflict")]
    public IActionResult MvcConflict() => Conflict();

    [HttpGet("typed-not-found")]
    public ProbePayload TypedNotFound() =>
        throw new NotFoundException(ErrorCode.COMMON_NOT_FOUND, "Probe delivery 7 does not exist.");

    [HttpGet("conflict")]
    public ProbePayload ConflictFailure() =>
        throw new ConflictException(ErrorCode.COMMON_CONFLICT, "Probe row already exists.");

    [HttpGet("domain-rule")]
    public ProbePayload DomainRule() =>
        throw new DomainRuleException(
            ErrorCode.COMMON_CONFLICT,
            "Probe transition Delivered -> Pending is not permitted.");

    [HttpGet("validation")]
    public ProbePayload Validation() =>
        throw new ValidationException(
            ErrorCode.COMMON_VALIDATION_FAILED,
            "Probe validation failed.",
            [
                new FieldError("rating", nameof(ErrorCode.PERSISTENCE_CHECK_VIOLATION)),
                new FieldError("packageWeightKg", nameof(ErrorCode.COMMON_VALIDATION_FAILED)),
            ]);

    [HttpGet("validation-unknown-key")]
    public ProbePayload ValidationUnknownKey() =>
        throw new ValidationException(
            ErrorCode.COMMON_VALIDATION_FAILED,
            "Probe validation failed on an unmapped key.",
            [new FieldError("rating", UnknownMessageKey)]);

    [HttpGet("validator")]
    public async Task<ProbePayload> ValidatorFailure(CancellationToken cancellationToken)
    {
        await new ProbeCommandValidator().EnsureValidAsync(
            new ProbeCommand(Title: null, Rating: 9),
            cancellationToken);

        return new ProbePayload("unreachable", 0);
    }

    [HttpGet("no-content")]
    public IActionResult NoContentResponse() => NoContent();

    // JsonResult is not an ObjectResult, so the envelope filter must handle it separately.
    [HttpGet("json-result")]
    public IActionResult JsonResultResponse() => new JsonResult(new ProbePayload("json", 7));

    [HttpGet("forbidden")]
    public ProbePayload Forbidden() =>
        throw new ForbiddenException(ErrorCode.AUTH_FORBIDDEN, "Probe principal owns no such row.");

    [HttpGet("boom")]
    public ProbePayload Boom() => throw new InvalidOperationException("boom");

    [Authorize]
    [HttpGet("authenticated")]
    public ProbePayload Authenticated() => new("authenticated", 1);

    [Authorize(Policy = ProbeAuthentication.PolicyName)]
    [HttpGet("authorized")]
    public ProbePayload Authorized() => new("authorized", 1);

    [HttpPost("model-state")]
    public ProbeModelStatePayload PostModel([FromBody] ProbeModel model) =>
        new(ModelState.IsValid, model.Name);

    [HttpGet("culture")]
    public ProbeCulturePayload Culture() =>
        new(CultureInfo.CurrentCulture.Name, CultureInfo.CurrentUICulture.Name);

    [HttpPost("persist-review")]
    public async Task<ProbePayload> PersistReview(
        [FromServices] IUnitOfWorkFactory unitOfWorkFactory,
        [FromQuery] int deliveryId,
        [FromQuery] int clientId,
        [FromQuery] int rating,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(unitOfWorkFactory);

        await using var unitOfWork = await unitOfWorkFactory.CreateAsync(cancellationToken);

        unitOfWork.Reviews.Add(new Review
        {
            DeliveryId = deliveryId,
            ClientId = new ClientId(clientId),
            Rating = rating,
            Text = "Wire-contract probe",
            CreatedAt = Seed.Instant,
        });

        await unitOfWork.CommitAsync(cancellationToken);

        return new ProbePayload("persisted", rating);
    }

    // Deliberately absent from ErrorMessages.resx, to exercise the fallback.
    public const string UnknownMessageKey = "PROBE_KEY_THAT_IS_NOT_IN_THE_CATALOGUE";
}

public sealed record ProbePayload(string Name, int Value);

public sealed record ProbeStatusPayload(DeliveryStatus Status);

public sealed record ProbeModelStatePayload(bool ModelStateIsValid, string? Name);

public sealed record ProbeCulturePayload(string Culture, string UiCulture);

public sealed class ProbeModel
{
    [Required]
    public string? Name { get; set; }
}

public sealed record ProbeCommand(string? Title, int Rating);

public sealed class ProbeCommandValidator : AbstractValidator<ProbeCommand>
{
    public ProbeCommandValidator()
    {
        RuleFor(command => command.Title)
            .NotEmpty()
            .WithMessage(nameof(ErrorCode.COMMON_VALIDATION_FAILED));

        RuleFor(command => command.Rating)
            .InclusiveBetween(1, 5)
            .WithMessage(nameof(ErrorCode.PERSISTENCE_CHECK_VIOLATION));
    }
}

public static class ProbeAuthentication
{
    public const string SchemeName = "Probe";

    public const string PolicyName = "ProbePolicy";

    public const string ClaimType = "probe";

    public const string ClaimValue = "allowed";

    public const string UserHeader = "X-Probe-User";

    public const string ClaimHeader = "X-Probe-Claim";
}

// Challenge and forbid call the production EnvelopeAuthenticationEvents, as the real schemes do.
public sealed class ProbeAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue(ProbeAuthentication.UserHeader, out var user))
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        var claims = new List<Claim> { new(ClaimTypes.Name, user.ToString()) };

        if (Request.Headers.ContainsKey(ProbeAuthentication.ClaimHeader))
        {
            claims.Add(new Claim(ProbeAuthentication.ClaimType, ProbeAuthentication.ClaimValue));
        }

        var identity = new ClaimsIdentity(claims, ProbeAuthentication.SchemeName);
        var ticket = new AuthenticationTicket(
            new ClaimsPrincipal(identity),
            ProbeAuthentication.SchemeName);

        return Task.FromResult(AuthenticateResult.Success(ticket));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties) =>
        EnvelopeAuthenticationEvents.WriteChallengeAsync(Context);

    protected override Task HandleForbiddenAsync(AuthenticationProperties properties) =>
        EnvelopeAuthenticationEvents.WriteForbiddenAsync(Context);
}
