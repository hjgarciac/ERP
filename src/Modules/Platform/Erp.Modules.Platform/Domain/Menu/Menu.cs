using Erp.SharedKernel.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Platform.Domain.Menu;

/// <summary>Ítem de menú declarado por un módulo. La aplicación solo lo lee: lo escribe el despliegue.</summary>
public sealed class MenuItem
{
    public string Code { get; init; } = string.Empty;

    public string? ParentCode { get; init; }

    public string Module { get; init; } = string.Empty;

    public int SortOrder { get; init; }

    public string Icon { get; init; } = string.Empty;

    /// <summary>Ruta del frontend; <c>null</c> = solo agrupa.</summary>
    public string? Route { get; init; }

    public string LabelKey { get; init; } = string.Empty;

    public string? Permission { get; init; }

    /// <summary>Funcionalidad fina del plan, además del módulo.</summary>
    public string? Feature { get; init; }

    public string? Flag { get; init; }

    public bool CanHide { get; init; } = true;

    /// <summary>Ya ningún módulo lo declara.</summary>
    public DateTimeOffset? RetiredAt { get; init; }
}

/// <summary>Lo que el administrador de un tenant cambió de un ítem. Sin fila, el ítem está como lo declara su módulo.</summary>
public sealed class MenuOverride : TenantOwnedEntity<Guid>
{
    public const int LabelMaxLength = 60;

    private MenuOverride(Guid id, string itemCode)
        : base(id) => ItemCode = itemCode;

    public string ItemCode { get; private set; }

    /// <summary>Posición entre sus hermanos; <c>null</c> = detrás de los que la tengan, en el orden declarado.</summary>
    public int? SortOrder { get; private set; }

    public bool IsHidden { get; private set; }

    /// <summary>Nombre propio del tenant, igual en todos los idiomas; <c>null</c> = el traducido.</summary>
    public string? Label { get; private set; }

    public static MenuOverride For(string itemCode, int? sortOrder, bool isHidden, string? label)
    {
        var created = new MenuOverride(Guid.CreateVersion7(), itemCode);
        created.Change(sortOrder, isHidden, label);
        return created;
    }

    /// <summary>Aplica el cambio y dice si lo hubo. El nombre ya debe venir de <see cref="NormalizeLabel"/>.</summary>
    public bool Change(int? sortOrder, bool isHidden, string? label)
    {
        if ((SortOrder, IsHidden, Label) == (sortOrder, isHidden, label))
        {
            return false;
        }

        (SortOrder, IsHidden, Label) = (sortOrder, isHidden, label);
        return true;
    }

    /// <summary>Nombre sin espacios sobrantes; vacío = sin nombre propio.</summary>
    public static Result<string?> NormalizeLabel(string? label)
    {
        var text = label?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            return Result.Success<string?>(null);
        }

        return text.Length > LabelMaxLength || text.Any(char.IsControl)
            ? Result.Failure<string?>(MenuErrors.LabelInvalid)
            : Result.Success<string?>(text);
    }
}

/// <summary>Ítem que un usuario marcó como favorito.</summary>
public sealed class MenuFavorite : ITenantOwned
{
    public Guid TenantId { get; private set; }

    /// <summary>Ficha del usuario.</summary>
    public Guid UserId { get; private set; }

    public string ItemCode { get; private set; } = string.Empty;

    public DateTimeOffset AddedAt { get; private set; }
}

/// <summary>Última vez que un usuario abrió un ítem.</summary>
public sealed class MenuRecent : ITenantOwned
{
    public Guid TenantId { get; private set; }

    /// <summary>Ficha del usuario.</summary>
    public Guid UserId { get; private set; }

    public string ItemCode { get; private set; } = string.Empty;

    public DateTimeOffset OpenedAt { get; private set; }
}

/// <summary>Errores del menú. Sus códigos son contrato público.</summary>
public static class MenuErrors
{
    public static readonly Error ItemNotFound = Error.NotFound("platform.menu.item_not_found", "El ítem no está en su menú.");

    public static readonly Error ItemUnknown =
        Error.Validation("platform.menu.item_unknown", "Un ítem no existe, está repetido o no está en el plan.");

    public static readonly Error ItemRequired =
        Error.Validation("platform.menu.item_required", "Este ítem no se puede ocultar: sin él no podría deshacer los cambios.");

    public static readonly Error LabelInvalid = Error.Validation(
        "platform.menu.label_invalid", $"El nombre admite hasta {MenuOverride.LabelMaxLength} caracteres en una sola línea.");
}
