---
status: propuesto
date: 2026-12-12
---
# ADR-0013: Menú dinámico por usuario

## Contexto
Lo que cada persona ve depende del plan del tenant, de sus roles y de los flags. Con el menú escrito en el frontend, cada
módulo nuevo obligaba a tocar la carcasa y a repetir allí las reglas de la Api. Además, cada tenant quiere su propio orden.

## Decisión
- **Cada módulo declara sus ítems en código** (padre, orden, icono, ruta, permiso, funcionalidad, flag) con `AddMenuItems`, y
  sus textos en `Translations/{idioma}.json`. Una declaración incoherente impide arrancar.
- **`platform.menu_item` es una copia de esas declaraciones**, en la base de plataforma. La actualiza `Erp.Migrator up`: la app
  no escribe en ella al arrancar, y su rol en la base solo puede leerla.
- **`platform.menu_override` guarda solo lo que el tenant cambia** (posición, oculto, nombre), en su propia base y con RLS. Los
  grupos que nadie reordenó no guardan posición: un ítem nuevo cae en su sitio. Lo que el administrador no ve al reordenar (un
  módulo fuera del plan) conserva su lugar.
- **`GET /me/menu` devuelve derechos ∩ permisos ∩ flags**, traducido y en orden; un grupo sin hijos visibles no sale. Se guarda
  en Redis por usuario e idioma, y depende de las generaciones (ADR-0011) de accesos, derechos, flags y menú: cambiar
  cualquiera lo descarta. El cambio del menú publica además `MenuChanged` por outbox.
- **El menú no autoriza.** Ocultar un ítem no quita el permiso, ni mostrarlo lo da. La ruta del frontend comprueba el permiso
  con `requireAccess` y la Api lo exige en cada petición.
- **Favoritos y recientes** (los últimos 8) son del usuario, en la base del tenant. Se guardan por código de ítem y se filtran
  con el menú actual: si pierde el acceso desaparecen, y vuelven si lo recupera.
- **Arrastrar y soltar usa lo que trae el navegador**, sin dependencia nueva. Con teclado y en pantallas táctiles se ordena con
  los botones de subir y bajar.

## Uso en un módulo
- `services.AddMenuItems(modulo, assembly, new MenuItemDefinition(codigo, orden, icono) { Parent, Route, Permission, ... })`.
- Su texto en `Translations/es-CO.json` y `en-US.json`; en `<clave>.keywords`, sinónimos para la paleta separados por comas.
- En `web/`: la ruta con `beforeLoad: requireAccess({ permission })` y, si el icono es nuevo, en `shared/layout/MenuIcon.tsx`.

## Consecuencias
- Desplegar un ítem nuevo exige ejecutar el migrador; sin eso no aparece.
- Si Redis no responde justo al cambiar algo, o un derecho vence por fecha, el menú anterior puede verse hasta un minuto.
- Una sesión ya abierta vuelve a pedir el menú al recuperar el foco, al recibir un «sin permiso» y cada cinco minutos.
- El nombre que pone un administrador es uno solo para todos los idiomas.
- Un ítem no se puede mover a otro grupo.
- El permiso de la ruta del frontend se escribe aparte del ítem: deben coincidir.
