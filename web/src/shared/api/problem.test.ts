import { ApiError, errorMessageKey, toApiError } from './problem';
import i18n from '@/shared/i18n';
import { fieldErrorMessage, localizeArgs, translateError } from './queryClient';

describe('toApiError', () => {
  it('conserva el código estable y las extensiones del ProblemDetails', () => {
    const error = toApiError(403, { title: 'Acceso denegado.', status: 403, code: 'auth.scope_denied', traceId: 'abc' });
    expect(error).toBeInstanceOf(ApiError);
    expect(error.code).toBe('auth.scope_denied');
    expect(error.problem.traceId).toBe('abc');
  });

  it('usa un código genérico por status cuando la respuesta no trae code (p. ej. 502 del proxy)', () => {
    expect(toApiError(502, 'Bad Gateway').code).toBe('http.server_error');
    expect(toApiError(404, undefined).code).toBe('http.not_found');
  });

  it('expone los errores de validación por campo', () => {
    const error = toApiError(400, { code: 'catalog.product.invalid', errors: { sku: [{ code: 'validation.not_empty' }] } });
    expect(error.fieldErrors).toEqual({ sku: [{ code: 'validation.not_empty' }] });
    expect(fieldErrorMessage(error, 'sku')).toBe('Este campo es obligatorio.');
    expect(fieldErrorMessage(error, 'name')).toBeUndefined();
  });
});

describe('ApiError', () => {
  it.each([
    [0, true],
    [408, true],
    [429, true],
    [503, true],
    [400, false],
    [409, false],
    [500, false],
  ])('status %i → transitorio: %s', (status, transient) => {
    expect(new ApiError(status, {}).isTransient).toBe(transient);
  });
});

describe('traducción de errores', () => {
  it('traduce por code y, si no hay traducción, por status', () => {
    expect(translateError(new ApiError(403, { code: 'auth.plan_feature_disabled' }))).toBe('Tu plan no incluye esta funcionalidad.');
    expect(translateError(new ApiError(409, { code: 'sales.order.unknown_code' }))).toBe(
      'Otro usuario modificó este registro. Recarga e intenta de nuevo.',
    );
    expect(errorMessageKey(new Error('x')).key).toBe('errors:client.unexpected');
  });

  it('escribe los decimales de los valores del mensaje con el formato del idioma', async () => {
    const error = new ApiError(409, { code: 'sales.discount.approval_required', args: { required: 12.6 } });
    expect(translateError(error)).toBe('El descuento de 12,6 % supera tu límite. Solicita la aprobación de descuento.');
    await i18n.changeLanguage('en-US');
    expect(translateError(error)).toContain('12.6');
    await i18n.changeLanguage('es-CO');
    // Los enteros no se tocan: una línea 1500 no se vuelve «1.500».
    expect(localizeArgs({ line: 1500, sku: 'X', share: 0.25 })).toEqual({ line: 1500, sku: 'X', share: '0,25' });
  });

  it('escribe con separador de miles los montos de un error que trae moneda', () => {
    const error = new ApiError(409, {
      code: 'sales.credit.approval_required',
      args: { available: 20000, requested: 36000.5, currency: 'COP' },
    });
    expect(translateError(error)).toBe(
      'El cliente supera su cupo: tiene 20.000 COP disponibles y la venta pide 36.000,5. Solicita la aprobación de crédito.',
    );
  });

  it('dice qué sucursal y qué tipo de documento no tienen serie de numeración', async () => {
    const error = new ApiError(422, {
      code: 'organization.numbering.not_configured',
      args: { documentType: 'sales.pos_ticket', branchCode: 'BAQ', branchName: 'Barranquilla' },
    });
    expect(translateError(error)).toBe(
      'La sucursal BAQ – Barranquilla no tiene una serie vigente para «Documento de punto de venta». Regístrala en Numeración.',
    );
    await i18n.changeLanguage('en-US');
    expect(translateError(error)).toBe(
      'Branch BAQ – Barranquilla has no valid series for “Point-of-sale ticket”. Register one in Numbering.',
    );
    await i18n.changeLanguage('es-CO');
  });

  it('sigue el idioma activo', async () => {
    await i18n.changeLanguage('en-US');
    expect(translateError(ApiError.network())).toBe('Cannot reach the server. Check your network and try again.');
    await i18n.changeLanguage('es-CO');
  });
});
