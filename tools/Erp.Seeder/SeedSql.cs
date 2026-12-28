using System.Globalization;
using Erp.Modules.Purchasing.Contracts;
using Erp.Modules.Sales.Contracts;

namespace Erp.Seeder;

/// <summary>
/// SQL que genera los datos dentro de PostgreSQL. Todo sale de un número de documento, línea o producto pasado por un hash: no hay azar.
/// Los ids se calculan igual, así que los lotes no se consultan entre sí. Escribe en tablas de varios módulos porque es una herramienta
/// de medición, no código de negocio.
/// </summary>
internal static class SeedSql
{
    // TODO-LEGAL: impuesto inventado; solo da cifras que sumar.
    private const string TaxRate = "0.10";

    private const string By = "created_at, created_by";

    /// <summary>Entero de 0 a <paramref name="modulo"/> - 1 que depende de <paramref name="n"/>.</summary>
    private static string Pick(string n, int salt, int modulo) => string.Create(
        CultureInfo.InvariantCulture, $"((hashint8extended(({n})::bigint, {salt}) & 9223372036854775807) % {modulo})::int");

    /// <summary>Número de 1 a <paramref name="count"/> con sesgo: los primeros salen mucho más, como en un catálogo real.</summary>
    private static string Skewed(string n, int salt, string count) =>
        $"(1 + floor({count} * power({Pick(n, salt, 1_000_000)} / 1000000.0, 2)))::int";

    /// <summary>UUID v7: ordenado por <paramref name="milliseconds"/>, como los de la aplicación, para no castigar los índices.</summary>
    private static string Id(string kind, string n, string milliseconds) =>
        $"(lpad(to_hex(({milliseconds})::bigint), 12, '0') || '7' || substr(md5(@Tenant::text || '{kind}' || ({n})::text), 1, 3) || 'a' || " +
        $"substr(md5(@Tenant::text || '{kind}' || ({n})::text), 4, 15))::uuid";

    private static string Master(string kind, string n) => Id(kind, n, $"1767225600000 + ({n})");

    private static string Cost(string product) => $"((1 + {Pick(product, 13, 400)}) * 300)::numeric";

    public static readonly string Masters =
        $"""
        INSERT INTO organization.company (tenant_id, id, legal_name, country_code, base_currency, ext, is_active, {By})
        VALUES (@Tenant, {Master("company", "1")}, @CompanyName, 'CO', 'COP', '{"{}"}', true, now(), @By);

        INSERT INTO organization.branch (tenant_id, id, company_id, code, name, time_zone, is_active, {By})
        SELECT @Tenant, {Master("branch", "n")}, {Master("company", "1")}, 'SIN-' || n, 'Sucursal sintética ' || n, 'America/Bogota', true, now(), @By
          FROM generate_series(1, 2) AS n;

        INSERT INTO organization.warehouse (tenant_id, id, branch_id, code, name, type, allows_negative_stock, is_active, {By})
        SELECT @Tenant, {Master("warehouse", "n")}, {Master("branch", "(n + 1) / 2")}, 'SIN-' || n, 'Almacén sintético ' || n, 'normal', false, true, now(), @By
          FROM generate_series(1, @Warehouses) AS n;

        INSERT INTO catalog.products (tenant_id, id, sku, name, {By})
        SELECT @Tenant, {Master("product", "n")}, 'SIN-' || lpad(n::text, 6, '0'), 'Producto sintético ' || n, now(), @By
          FROM generate_series(1, @Products) AS n;

        INSERT INTO parties.party (tenant_id, id, kind, id_type, id_number, legal_name, display_name, is_active, {By})
        SELECT @Tenant, {Master("party", "n")}, 'organization', 'tax_id', 'SIN-' || n, 'Tercero sintético ' || n, 'Tercero sintético ' || n, true, now(), @By
          FROM generate_series(1, @Customers + @Suppliers + @Salespeople) AS n;

        -- Primero los clientes, luego los proveedores y al final los vendedores.
        INSERT INTO parties.party_role (tenant_id, id, party_id, role, is_active, payment_term_days, {By})
        SELECT @Tenant, {Master("role", "n")}, {Master("party", "n")},
               CASE WHEN n <= @Customers THEN 'customer' WHEN n <= @Customers + @Suppliers THEN 'supplier' ELSE 'salesperson' END, true,
               CASE WHEN n <= @Customers + @Suppliers THEN 30 END, now(), @By
          FROM generate_series(1, @Customers + @Suppliers + @Salespeople) AS n;
        """;

    /// <summary>Un lote de ventas, en una transacción: borradores, líneas, emisión, existencias, cartera y transmisión.</summary>
    public static readonly string Sales =
        $"""
        -- Compilar las expresiones de un lote pequeño tarda más que generarlo.
        SET LOCAL jit = off;
        CREATE TEMP TABLE seed_document (
          n bigint, id uuid, document_type text, day date, issued_at timestamptz, branch int, warehouse int, customer int, salesperson int,
          on_credit boolean, voided boolean, line_count int) ON COMMIT DROP;
        CREATE TEMP TABLE seed_line (
          document_id uuid, id uuid, number int, product int, warehouse int, quantity numeric, price numeric, percent numeric, gross numeric,
          discount numeric, net numeric, tax numeric, cost numeric) ON COMMIT DROP;

        INSERT INTO seed_document
        SELECT d.n, {Id("document", "d.n", "extract(epoch FROM d.day)::bigint * 1000 + d.n % 86400000")},
               CASE WHEN {Pick("d.n", 5, 100)} < 3 THEN '{SalesDocumentTypes.CreditNote}' WHEN {Pick("d.n", 5, 100)} < 45 THEN '{SalesDocumentTypes.PosTicket}'
                    ELSE '{SalesDocumentTypes.Invoice}' END,
               d.day, least(d.day::timestamp AT TIME ZONE 'UTC' + interval '13 hours' + d.n % 36000 * interval '1 second', now()),
               d.branch, d.branch * 2 - {Pick("d.n", 2, 2)}, {Skewed("d.n", 3, "@Customers")}, 1 + {Pick("d.n", 8, 20)},
               {Pick("d.n", 4, 10)} < 4, {Pick("d.n", 6, 200)} = 0, 1 + {Pick("d.n", 7, 7)}
          FROM (SELECT n, @Start + ((n - 1) * @Days / @Documents)::int AS day, CASE WHEN {Pick("n", 1, 10)} < 6 THEN 1 ELSE 2 END AS branch
                  FROM generate_series(@First::bigint, @Last::bigint) AS n) AS d;

        INSERT INTO seed_line
        SELECT p.document_id, p.id, p.number, p.product, p.warehouse, p.quantity, p.price, p.percent, p.gross, p.gross - p.net, p.net,
               round(p.net * {TaxRate}, 2), {Cost("p.product")}
          FROM (SELECT l.*, l.quantity * l.price AS gross, round(l.quantity * l.price * (1 - l.percent / 100), 2) AS net
                  FROM (SELECT d.id AS document_id, d.warehouse, l.number, i.product,
                               {Id("line", "d.n * 10 + l.number", "extract(epoch FROM d.day)::bigint * 1000 + d.n % 86400000")} AS id,
                               (1 + {Pick("d.n * 10 + l.number", 12, 10)})::numeric AS quantity, ((1 + {Pick("i.product", 13, 400)}) * 500)::numeric AS price,
                               (CASE {Pick("d.n * 10 + l.number", 14, 10)} WHEN 0 THEN 10 WHEN 1 THEN 5 ELSE 0 END)::numeric AS percent
                          FROM seed_document AS d
                         CROSS JOIN LATERAL generate_series(1, d.line_count) AS l (number)
                         CROSS JOIN LATERAL (SELECT {Skewed("d.n * 10 + l.number", 11, "@Products")} AS product) AS i) AS l) AS p;
        ANALYZE seed_document;
        ANALYZE seed_line;

        INSERT INTO sales.document
               (tenant_id, id, document_type, company_id, branch_id, party_id, document_date, posting_date, currency_code, base_currency_code,
                exchange_rate, exchange_rate_source, subtotal, discount_total, net_total, tax_total, withholding_total, rounding_adjustment, total,
                payable_total, base_total, rounding_scope, status, fiscal_status, ext, {By})
        SELECT @Tenant, d.id, d.document_type, {Master("company", "1")}, {Master("branch", "d.branch")}, {Master("party", "d.customer")}, d.day, d.day, 'COP',
               'COP', 1, 'same_currency', t.gross, t.discount, t.net, t.tax, 0, 0, t.net + t.tax, t.net + t.tax, t.net + t.tax, 1, 'draft', 'none', '{"{}"}',
               d.issued_at, @By
          FROM seed_document AS d
          JOIN (SELECT document_id, sum(gross) AS gross, sum(discount) AS discount, sum(net) AS net, sum(tax) AS tax FROM seed_line GROUP BY 1) AS t
            ON t.document_id = d.id;

        INSERT INTO sales.document_line
               (tenant_id, id, document_id, line_number, kind, product_id, description, quantity, unit, quantity_base, unit_price, price_includes_tax,
                discount_percent, discount_amount, warehouse_id, gross_amount, discount_total, net_amount, tax_amount, withholding_amount, total, ext, {By})
        SELECT @Tenant, l.id, l.document_id, l.number, 1, {Master("product", "l.product")}, 'Producto sintético ' || l.product, l.quantity, 'unit',
               l.quantity, l.price, false, l.percent, 0, {Master("warehouse", "l.warehouse")}, l.gross, l.discount, l.net, l.tax, 0, l.net + l.tax, '{"{}"}',
               now(), @By
          FROM seed_line AS l;

        INSERT INTO sales.sales_terms
               (tenant_id, document_id, payment_kind, credit_days, installment_count, interval_days, salesperson_id, global_discount_percent, {By})
        SELECT @Tenant, d.id, CASE WHEN d.on_credit THEN 2 ELSE 1 END, CASE WHEN d.on_credit THEN 30 ELSE 0 END, 0, 0,
               {Master("party", "@Customers + @Suppliers + d.salesperson")}, 0, now(), @By
          FROM seed_document AS d;

        INSERT INTO sales.return_line (tenant_id, line_id, document_id, disposition, warehouse_id, {By})
        SELECT @Tenant, l.id, d.id, 1, {Master("warehouse", "l.warehouse")}, now(), @By
          FROM seed_document AS d JOIN seed_line AS l ON l.document_id = d.id WHERE d.document_type = '{SalesDocumentTypes.CreditNote}';

        UPDATE sales.document AS s
           SET status = CASE WHEN d.voided THEN 'voided' ELSE 'issued' END, issued_at = d.issued_at, issued_by = @By, number = d.n, number_text = 'SIN-' || d.n,
               voided_at = CASE WHEN d.voided THEN d.issued_at END, fiscal_status = CASE WHEN d.document_type = '{SalesDocumentTypes.PosTicket}' THEN 'none' ELSE 'validated' END
          FROM seed_document AS d WHERE s.tenant_id = @Tenant AND s.id = d.id;

        -- Todos los vendedores al 5 %; lo anulado se compensa el mismo día.
        INSERT INTO sales.commission_entry
               (tenant_id, id, company_id, branch_id, document_id, salesperson_id, date, is_reversal, percent, base_amount, amount, {By})
        SELECT @Tenant, gen_random_uuid(), s.company_id, s.branch_id, s.id, t.salesperson_id, s.document_date, r.reversal, 5, r.sign * s.net_total,
               round(r.sign * s.net_total * 0.05, 4), now(), @By
          FROM seed_document AS d
          JOIN sales.document AS s ON s.tenant_id = @Tenant AND s.id = d.id
          JOIN sales.sales_terms AS t ON t.tenant_id = @Tenant AND t.document_id = d.id
         CROSS JOIN LATERAL (SELECT v.reversal, CASE WHEN (d.document_type = '{SalesDocumentTypes.CreditNote}') = v.reversal THEN 1 ELSE -1 END AS sign
                               FROM (VALUES (false), (true)) AS v (reversal) WHERE NOT v.reversal OR d.voided) AS r;

        INSERT INTO inventory.stock_movement
               (tenant_id, created_at, product_id, warehouse_id, kind, quantity, unit, qty_base, unit_cost, source_type, source_id, source_line_id,
                posting_date, company_id, cost_basis, cost_id, value, created_by)
        SELECT @Tenant, now(), {Master("product", "l.product")}, {Master("warehouse", "l.warehouse")}, CASE WHEN r.returned THEN 'sale_return' ELSE 'sale' END,
               r.sign * l.quantity, 'unit', r.sign * l.quantity, l.cost, CASE WHEN r.returned THEN '{SalesDocumentTypes.Return}' ELSE d.document_type END, d.id, l.id,
               d.day, {Master("company", "1")}, CASE WHEN r.returned THEN 'document' ELSE 'average' END, {Master("cost", "l.product")},
               r.sign * l.quantity * l.cost, @By
          FROM seed_document AS d
          JOIN seed_line AS l ON l.document_id = d.id
         CROSS JOIN LATERAL (SELECT d.document_type = '{SalesDocumentTypes.CreditNote}' AS returned,
                                    CASE WHEN d.document_type = '{SalesDocumentTypes.CreditNote}' THEN 1 ELSE -1 END AS sign) AS r
         WHERE NOT d.voided;

        -- Lo que tiene más de dos meses casi siempre está pagado.
        INSERT INTO receivables.open_item
               (tenant_id, id, company_id, branch_id, party_id, side, nature, source_type, source_id, number, document_date, due_date, currency, amount, applied,
                base_currency, base_amount, base_applied, indexed, {By})
        SELECT @Tenant, d.id, {Master("company", "1")}, {Master("branch", "d.branch")}, {Master("party", "d.customer")}, 1, d.nature, d.document_type, d.id,
               'SIN-' || d.n, d.day, d.day + 30, 'COP', d.total, d.applied, 'COP', d.total, d.applied, false, now(), @By
          FROM (SELECT d.*, s.total, CASE WHEN d.document_type = '{SalesDocumentTypes.CreditNote}' THEN 2 ELSE 1 END AS nature,
                       CASE WHEN @End - d.day > 60 AND {Pick("d.n", 20, 100)} < 96 THEN s.total WHEN {Pick("d.n", 21, 10)} < 3 THEN round(s.total / 2, 2) ELSE 0 END AS applied
                  FROM seed_document AS d JOIN sales.document AS s ON s.tenant_id = @Tenant AND s.id = d.id
                 WHERE d.on_credit AND NOT d.voided) AS d;

        INSERT INTO receivables.item_installment (tenant_id, id, open_item_id, number, due_date, amount, {By})
        SELECT @Tenant, d.id, d.id, 1, d.day + 30, s.total, now(), @By
          FROM seed_document AS d JOIN sales.document AS s ON s.tenant_id = @Tenant AND s.id = d.id
         WHERE d.on_credit AND NOT d.voided AND d.document_type <> '{SalesDocumentTypes.CreditNote}';

        -- Ya transmitidos: sin próximo intento, el worker no los toca.
        INSERT INTO localization.fiscal_submission
               (tenant_id, id, company_id, branch_id, store, document_id, document_type, number, issued_at, round, status, may_have_arrived, attempts, waits,
                in_contingency, settled_at, {By})
        SELECT @Tenant, d.id, {Master("company", "1")}, {Master("branch", "d.branch")}, 'sales', d.id, d.document_type, 'SIN-' || d.n, d.issued_at, 1,
               CASE WHEN {Pick("d.n", 30, 100)} < 97 THEN 'accepted' WHEN {Pick("d.n", 30, 100)} < 99 THEN 'rejected' ELSE 'failed' END, true, 1, 0, false,
               d.issued_at, now(), @By
          FROM seed_document AS d WHERE d.document_type <> '{SalesDocumentTypes.PosTicket}';
        """;

    /// <summary>
    /// Lo que hace posible lo vendido: existencia inicial y una compra al empezar cada mes por lo que se vendió en él, así nunca queda
    /// en negativo. Además, traslados y ajustes para que haya de todos los tipos.
    /// </summary>
    public static readonly string Supply =
        $"""
        -- Los ids se calculan en cada comparación: con bucles anidados, un hash por cada par de filas.
        SET LOCAL jit = off;
        SET LOCAL enable_nestloop = off;
        CREATE TEMP TABLE seed_supply (product int, warehouse int, kind text, day date, quantity numeric, source_type text, basis text) ON COMMIT DROP;
        INSERT INTO seed_supply
        SELECT p, w, 'opening_balance', @Start, @Opening, 'inventory.adjustment', 'document'
          FROM generate_series(1, @Products) AS p, generate_series(1, @Warehouses) AS w
        UNION ALL
        SELECT p.n, w.n, 'purchase_receipt', greatest(m.month, @Start), m.sold, 'purchasing.receipt', 'document'
          FROM (SELECT product_id, warehouse_id, date_trunc('month', posting_date)::date AS month, -sum(qty_base) AS sold
                  FROM inventory.stock_movement WHERE tenant_id = @Tenant AND company_id = {Master("company", "1")} AND kind = 'sale' GROUP BY 1, 2, 3) AS m
          JOIN (SELECT n, {Master("product", "n")} AS id FROM generate_series(1, @Products) AS n) AS p ON p.id = m.product_id
          JOIN (SELECT n, {Master("warehouse", "n")} AS id FROM generate_series(1, @Warehouses) AS n) AS w ON w.id = m.warehouse_id
        UNION ALL
        SELECT p, w, 'adjustment', m::date, 2, 'inventory.adjustment', 'document'
          FROM generate_series(1, @Products) AS p, generate_series(1, @Warehouses) AS w, generate_series(@Start::timestamp, @End::timestamp, interval '1 month') AS m
         WHERE {Pick("p", 31, 20)} = 0
        UNION ALL
        SELECT p, b * 2 - 1 + side, CASE side WHEN 0 THEN 'transfer_out' ELSE 'transfer_in' END, @Start + m * 30, CASE side WHEN 0 THEN -1 ELSE 1 END,
               'inventory.transfer', CASE side WHEN 0 THEN 'average' ELSE 'transfer' END
          FROM generate_series(1, @Products) AS p, generate_series(1, 2) AS b, generate_series(0, least(@Days / 30 - 1, 20)) AS m, generate_series(0, 1) AS side
         WHERE {Pick("p", 32, 10)} = 0;

        INSERT INTO inventory.stock_movement
               (tenant_id, created_at, product_id, warehouse_id, kind, quantity, unit, qty_base, unit_cost, source_type, source_id, posting_date, company_id,
                cost_basis, cost_id, value, created_by)
        SELECT @Tenant, now(), {Master("product", "s.product")}, {Master("warehouse", "s.warehouse")}, s.kind, s.quantity, 'unit', s.quantity, {Cost("s.product")},
               s.source_type, {Id("supply", "s.warehouse", "extract(epoch FROM s.day)::bigint * 1000")}, s.day, {Master("company", "1")}, s.basis,
               {Master("cost", "s.product")}, s.quantity * {Cost("s.product")}, @By
          FROM seed_supply AS s;

        INSERT INTO inventory.stock_balance (tenant_id, id, product_id, warehouse_id, on_hand, reserved, in_transit, {By})
        SELECT @Tenant, gen_random_uuid(), product_id, warehouse_id, sum(qty_base), 0, 0, now(), @By
          FROM inventory.stock_movement WHERE tenant_id = @Tenant AND company_id = {Master("company", "1")} GROUP BY product_id, warehouse_id;

        INSERT INTO inventory.product_cost
               (tenant_id, id, product_id, company_id, quantity, value, average_cost, last_cost, last_posting_date, {By})
        SELECT @Tenant, {Master("cost", "p.n")}, {Master("product", "p.n")}, {Master("company", "1")}, b.on_hand, b.on_hand * {Cost("p.n")}, {Cost("p.n")},
               {Cost("p.n")}, @End, now(), @By
          FROM generate_series(1, @Products) AS p (n)
          JOIN (SELECT b.product_id, sum(b.on_hand) AS on_hand FROM inventory.stock_balance AS b
                 WHERE b.tenant_id = @Tenant AND b.warehouse_id IN (SELECT {Master("warehouse", "n")} FROM generate_series(1, @Warehouses) AS n) GROUP BY 1) AS b
            ON b.product_id = {Master("product", "p.n")};

        INSERT INTO inventory.stock_level (tenant_id, id, company_id, warehouse_id, product_id, min_quantity, max_quantity, {By})
        SELECT @Tenant, gen_random_uuid(), {Master("company", "1")}, {Master("warehouse", "w")}, {Master("product", "p")}, 20 + {Pick("p * 10 + w", 33, 14)},
               60 + {Pick("p * 10 + w", 34, 40)}, now(), @By
          FROM generate_series(1, @Products) AS p, generate_series(1, @Warehouses) AS w;
        """;

    /// <summary>Cuentas por pagar.</summary>
    public static readonly string Payables =
        $"""
        INSERT INTO receivables.open_item
               (tenant_id, id, company_id, branch_id, party_id, side, nature, source_type, source_id, number, document_date, due_date, currency, amount, applied,
                base_currency, base_amount, base_applied, indexed, {By})
        SELECT @Tenant, i.id, {Master("company", "1")}, {Master("branch", "i.branch")}, {Master("party", "@Customers + i.supplier")}, 2, 1,
               '{PurchasingDocumentTypes.Invoice}', i.id, 'SIN-' || i.n, i.day, i.day + 30, 'COP', i.amount, i.applied, 'COP', i.amount, i.applied, false, now(), @By
          FROM (SELECT i.*, CASE WHEN @End - i.day > 60 AND {Pick("i.n", 43, 100)} < 97 THEN i.amount ELSE 0 END AS applied
                  FROM (SELECT n, {Id("payable", "n", "extract(epoch FROM @Start)::bigint * 1000 + n")} AS id, 1 + {Pick("n", 40, 2)} AS branch,
                               1 + {Pick("n", 41, 100)} AS supplier, @Start + (n * @Days / (@Documents / 20 + 1))::int AS day,
                               ((1 + {Pick("n", 42, 5000)}) * 1000)::numeric AS amount
                          FROM generate_series(1::bigint, (@Documents / 20)::bigint) AS n) AS i) AS i;

        INSERT INTO receivables.item_installment (tenant_id, id, open_item_id, number, due_date, amount, {By})
        SELECT @Tenant, id, id, 1, due_date, amount, now(), @By FROM receivables.open_item
         WHERE tenant_id = @Tenant AND side = 2 AND company_id = {Master("company", "1")};
        """;

    /// <summary>Un lote de órdenes de compra: una de cada cincuenta sigue abierta.</summary>
    public static readonly string Orders =
        $"""
        CREATE TEMP TABLE seed_order (n bigint, id uuid, day date) ON COMMIT DROP;
        INSERT INTO seed_order
        SELECT n, {Id("order", "n", "extract(epoch FROM @Start)::bigint * 1000 + n")}, @Start + (n * @Days / (@Documents / 10 + 1))::int
          FROM generate_series(@First::bigint, @Last::bigint) AS n;

        INSERT INTO purchasing.document
               (tenant_id, id, document_type, company_id, branch_id, party_id, document_date, posting_date, currency_code, base_currency_code,
                exchange_rate, exchange_rate_source, subtotal, discount_total, net_total, tax_total, withholding_total, rounding_adjustment, total,
                payable_total, base_total, rounding_scope, status, fiscal_status, ext, {By})
        SELECT @Tenant, o.id, '{PurchasingDocumentTypes.Order}', {Master("company", "1")}, {Master("branch", $"1 + {Pick("o.n", 50, 2)}")},
               {Master("party", $"@Customers + 1 + {Pick("o.n", 51, 100)}")}, o.day, o.day, 'COP', 'COP', 1, 'same_currency', 40000, 0, 40000, 0, 0, 0, 40000, 40000,
               40000, 1, 'draft', 'none', '{"{}"}', now(), @By
          FROM seed_order AS o;

        INSERT INTO purchasing.document_line
               (tenant_id, id, document_id, line_number, kind, product_id, description, quantity, unit, quantity_base, unit_price, price_includes_tax,
                discount_percent, discount_amount, warehouse_id, gross_amount, discount_total, net_amount, tax_amount, withholding_amount, total, ext, {By})
        SELECT @Tenant, gen_random_uuid(), o.id, l, 1, {Master("product", $"1 + {Pick("o.n * 10 + l", 52, 1_000_000)} % @Products")}, 'Producto sintético', 10, 'unit', 10,
               1000, false, 0, 0, {Master("warehouse", $"(1 + {Pick("o.n", 50, 2)}) * 2 - {Pick("o.n", 53, 2)}")}, 10000, 0, 10000, 0, 0, 10000, '{"{}"}', now(), @By
          FROM seed_order AS o, generate_series(1, 4) AS l;

        UPDATE purchasing.document AS d
           SET status = CASE WHEN {Pick("o.n", 54, 50)} = 0 THEN 'issued' ELSE 'closed' END, issued_at = now(), issued_by = @By, number = o.n, number_text = 'SIN-' || o.n
          FROM seed_order AS o WHERE d.tenant_id = @Tenant AND d.id = o.id;
        """;

    /// <summary>
    /// Lo que hace falta para operar la empresa por la Api y no solo consultarla: administrador, moneda, precios y numeración. Con un
    /// paquete de localización, además sus datos fiscales y una conexión con el proveedor simulado.
    /// </summary>
    public static readonly string Operations =
        $"""
        INSERT INTO identity.app_user
               (tenant_id, id, keycloak_subject, email, first_name, last_name, display_name, status, language, time_zone, is_administrator, sync_status,
                activated_at, {By})
        SELECT @Tenant, a.id, a.id, 'admin@' || @Tenant || '.example', 'Admin', 'Sintético', 'Admin Sintético', 'active', 'es-CO', 'America/Bogota', true, 'synced',
               now(), now(), @By
          FROM (SELECT {Master("admin", "1")} AS id) AS a;

        INSERT INTO currencies.enabled_currency (tenant_id, id, code, decimal_places, rounding, is_active, {By})
        VALUES (@Tenant, {Master("currency", "1")}, 'COP', 2, 'half_up', true, now(), @By);

        INSERT INTO catalog.price_list (tenant_id, id, name, currency, prices_include_tax, is_default, is_active, {By})
        VALUES (@Tenant, {Master("price-list", "1")}, 'Precios sintéticos', 'COP', false, true, true, now(), @By);

        INSERT INTO catalog.price_list_item (tenant_id, id, price_list_id, product_id, uom, min_quantity, price, valid_from, is_voided, {By})
        SELECT @Tenant, {Master("price", "n")}, {Master("price-list", "1")}, {Master("product", "n")}, 'unit', 0, (1 + {Pick("n", 13, 400)}) * 500, @Start, false,
               now(), @By
          FROM generate_series(1, @Products) AS n;

        INSERT INTO organization.numbering_series
               (tenant_id, id, company_id, branch_id, document_type, code, prefix, range_from, next_number, valid_from, is_fiscal, is_active, version, {By})
        SELECT @Tenant, {Master("series", "b * 100 + t.n")}, {Master("company", "1")}, {Master("branch", "b")}, t.type, 'S' || t.n, 'S' || t.n || b || '-', 1, 1,
               @Start, false, true, 1, now(), @By
          FROM generate_series(1, 2) AS b, unnest(@DocumentTypes::text[]) WITH ORDINALITY AS t (type, n);

        UPDATE catalog.products SET tax_category = @TaxCategory WHERE tenant_id = @Tenant AND @TaxCategory::text IS NOT NULL;

        UPDATE organization.company
           SET localization_package = @Package, localization_version = @PackageVersion, tax_id_type = @TaxIdType, tax_id = @TaxId, ext = @Ext::jsonb
         WHERE tenant_id = @Tenant AND id = {Master("company", "1")} AND @Package::text IS NOT NULL;

        INSERT INTO localization.fiscal_connection
               (tenant_id, id, company_id, package, provider, environment, contract, status, settings, tested_at, activated_at, {By})
        SELECT @Tenant, {Master("fiscal-connection", "1")}, {Master("company", "1")}, @Package, @FiscalProvider, 'simulated', 'default', 'active', '{"{}"}', now(),
               now(), now(), @By
         WHERE @FiscalProvider::text IS NOT NULL;
        """;

    /// <summary>Los ids con los que una prueba de carga usa el tenant: los productos y clientes que más se venden.</summary>
    public const string Operable =
        """
        SELECT (SELECT keycloak_subject FROM identity.app_user WHERE tenant_id = @Tenant AND is_administrator LIMIT 1) AS "Administrator",
               (SELECT id FROM organization.company WHERE tenant_id = @Tenant AND legal_name = @CompanyName) AS "Company",
               ARRAY(SELECT id FROM organization.branch WHERE tenant_id = @Tenant AND code LIKE 'SIN-%' ORDER BY code) AS "Branches",
               ARRAY(SELECT id FROM organization.warehouse WHERE tenant_id = @Tenant AND code LIKE 'SIN-%' ORDER BY code) AS "Warehouses",
               ARRAY(SELECT id FROM catalog.products WHERE tenant_id = @Tenant AND sku LIKE 'SIN-%' ORDER BY sku LIMIT 60) AS "Products",
               ARRAY(SELECT p.id FROM parties.party AS p JOIN parties.party_role AS r ON r.tenant_id = p.tenant_id AND r.party_id = p.id AND r.role = 'customer'
                      WHERE p.tenant_id = @Tenant ORDER BY length(p.id_number), p.id_number LIMIT 30) AS "Customers"
        """;

    public const string Count =
        """
        SELECT (SELECT count(*) FROM sales.document WHERE tenant_id = @Tenant AND company_id = @Company),
               (SELECT count(*) FROM sales.document_line AS l JOIN sales.document AS d ON d.tenant_id = l.tenant_id AND d.id = l.document_id
                 WHERE l.tenant_id = @Tenant AND d.company_id = @Company),
               (SELECT count(*) FROM inventory.stock_movement WHERE tenant_id = @Tenant AND company_id = @Company)
        """;

    /// <summary>
    /// Entre el primer lote y los demás. El control de documentos emitidos busca el documento por cada línea; sin estadísticas, PostgreSQL
    /// cree que el tenant está vacío y recorre todos sus documentos cada vez.
    /// </summary>
    public const string AnalyzeDocuments = "ANALYZE sales.document, sales.commission_entry, purchasing.document";

    /// <summary>Tablas que crecieron tanto que PostgreSQL necesita estadísticas nuevas antes de medir.</summary>
    public const string Analyze =
        """
        VACUUM ANALYZE sales.document, sales.document_line, sales.sales_terms, sales.return_line, sales.commission_entry, inventory.stock_movement, inventory.stock_balance,
                       inventory.product_cost, inventory.stock_level, receivables.open_item, receivables.item_installment, localization.fiscal_submission,
                       purchasing.document, purchasing.document_line, catalog.products, parties.party, parties.party_role
        """;

    public const string AnalyzeSummaries =
        "VACUUM ANALYZE reports.sales_product_daily, reports.sales_party_daily, reports.stock_movement_daily, reports.stock_daily, reports.pending_day";
}
