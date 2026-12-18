# Portal Docente UDLA

Portal para docentes: resumen de actividad, organización de estudiantes por curso, resultados KPI e historial de partidas. Los datos académicos se consultan desde PostgreSQL; las matrículas pueden administrarse desde las pantallas de cursos.

La interfaz utiliza el logotipo institucional en `PortalDocente/wwwroot/images/udla-logo.png` y una paleta de rojo, negro y tonos neutros. La marca conserva sus proporciones; el diseño se adapta a pantallas pequeñas.

## Componentes de interfaz

El loader de fantasma aparece durante envíos de formularios y navegación entre vistas completas; muestra un mensaje contextual y bloquea envíos repetidos mientras espera la respuesta. Los botones animados se usan en acciones principales y de riesgo. Los campos de acceso y administración conservan etiquetas visibles y estilos para foco, error y deshabilitado. Las animaciones respetan `prefers-reduced-motion`. La validación y el envío siguen siendo formularios MVC normales; el loader y el bloqueo preventivo del navegador requieren JavaScript.

Los componentes Uiverse.io conservan la atribución de sus autores en `PortalDocente/wwwroot/css/site.css`. La licencia MIT y el detalle de las adaptaciones están en [THIRD-PARTY-NOTICES.md](./THIRD-PARTY-NOTICES.md).

## Requisitos y ejecución

- .NET SDK 10
- PostgreSQL con la base `portal_docente` y el esquema existente del sistema

En desarrollo, `appsettings.Development.json` configura el host local, puerto, base y usuario. Guarda la contraseña únicamente en User Secrets:

```powershell
dotnet user-secrets set "ConnectionStrings:PortalCentral" "Host=localhost;Port=5432;Database=portal_docente;Username=postgres;Password=<tu-contraseña>" --project .\PortalDocente\PortalDocente.csproj
dotnet run --project .\PortalDocente\PortalDocente.csproj
```

En el primer comando, sustituye `******` por la contraseña de PostgreSQL de este entorno antes de ejecutarlo.
Si ya configuraste User Secrets en este equipo, basta iniciar el proyecto con F5 o ejecutar el segundo comando. No guardes credenciales en `appsettings*.json` ni las compartas en el repositorio.

En otros ambientes, configura `ConnectionStrings__PortalCentral` como variable de entorno. Si PostgreSQL no está disponible durante el inicio, el portal registra el error y permanece iniciado; una solicitud que requiera la base devuelve una página de error genérica. Sin cadena de conexión, el inicio falla con un error de configuración explícito.

Neon puede proporcionar su URI PostgreSQL como `DATABASE_URL`; el portal la convierte a una cadena compatible con Npgsql y conserva TLS y `channel_binding`. `ConnectionStrings__PortalCentral` tiene prioridad cuando se configura explícitamente. El archivo `.env.local` generado por `neon env pull` no se carga automáticamente en .NET: importa sus variables al entorno del proceso antes de iniciar el portal.

`GET /health/neon` comprueba conectividad con PostgreSQL, la disponibilidad del JWKS de Neon Auth y la función `hello` declarada en `neon.ts`. La autenticación de usuarios del portal continúa usando el esquema y las cookies existentes; el JWKS probe solo comprueba el servicio administrado y no cambia el flujo de inicio de sesión.

Para que `/health/neon` responda correctamente en Render, además de `DATABASE_URL` configura `NEON_AUTH_JWKS_URL` y `NEON_FUNCTION_HELLO_BASE_URL` con las direcciones de esos servicios en Neon. Estas dos variables solo habilitan sus comprobaciones de salud: el portal no depende de Neon Auth ni de la función para iniciar sesión o consultar datos. Si faltan, `/health/neon` informa `not_configured` y responde 503; el chequeo de disponibilidad de Render continúa usando `/health/live`.

El proyecto Neon está configurado para PostgreSQL, Auth y Functions. AI Gateway se omitió porque el plan Free no permite provisionarlo.

## Despliegue en Render

El repositorio incluye un `Dockerfile` multi-stage para .NET 10, un Blueprint `render.yaml` y el endpoint público `/health/live` para comprobar que la aplicación inició. El contenedor escucha en el puerto `10000`, confía en los encabezados del proxy HTTPS de Render y ejecuta la aplicación con el usuario no privilegiado de la imagen oficial. El `.dockerignore` excluye `.env.local`, `.neon`, archivos de compilación y dependencias locales.

1. Publica este repositorio en GitHub y en Render crea un **Blueprint** desde el repositorio. Render detectará `render.yaml` y construirá el servicio web `portal-docente` con Docker en Ohio, cerca del proyecto Neon `us-east-2`.
2. Cuando Render solicite `DATABASE_URL`, copia el valor actual de `DATABASE_URL` de `.env.local` (URI PostgreSQL con el host `-pooler`) o de Neon Console → **Connect**. Pégalo directamente en el campo secreto de Render; no lo agregues a `render.yaml`, al repositorio ni al Dockerfile. Si configuras o actualizas el valor después de crear el Blueprint, hazlo en **Environment** y selecciona guardar y desplegar.
3. Espera a que el build y el chequeo `/health/live` tengan éxito. Render usa el plan gratuito para evitar cargos inesperados; los servicios gratuitos pueden suspenderse cuando están inactivos y tardar en despertar.

La instancia necesita `DATABASE_URL` de Neon para conectar. El portal conserva su autenticación local con cookies; activar el servicio Neon Auth no migra por sí solo el inicio de sesión de la aplicación.

## Datos y acceso

El login consulta `usuarios`, comprueba que la cuenta esté activa y que tenga exactamente un rol permitido en `usuarios_roles`: `admin`, `docente` o `estudiante`. Los docentes necesitan perfil en `docentes`; los estudiantes necesitan perfil en `estudiantes`, pero sus credenciales se rechazan explícitamente en este portal. Las contraseñas se guardan con BCrypt.

Los administradores ingresan únicamente a la gestión de usuarios en `/Admin/Usuarios`. Desde allí pueden crear, consultar, actualizar y eliminar cuentas, asignando un rol único. No pueden consultar la información académica del docente. Las cuentas con matrículas, partidas o cohortes relacionadas no se eliminan; el último administrador activo tampoco puede quedar deshabilitado o perder su rol. La aplicación verifica la cuenta y su rol actual al validar cada solicitud autenticada.

Al crear o editar un docente, el administrador puede compartir con él cohortes existentes. El docente propietario conserva su acceso; las cohortes propias no se transfieren. El dashboard, la búsqueda, la paginación y los perfiles consultan los registros de las cohortes propias y compartidas. Un estudiante es visible si tiene una matrícula activa en una de esas cohortes o si sus partidas están asociadas a escenarios de esas cohortes. Para un estudiante sin matrícula activa, solo se muestran las partidas vinculadas a cohortes disponibles para ese docente. Los estados vacíos reflejan que la consulta no encontró registros; no se sustituyen por datos ficticios.

Los docentes consultan desde `/Cursos` los cursos de sus grupos propios y los que les han compartido explícitamente. También pueden crear cursos, lo que registra el curso y un grupo personal en una sola transacción, o editar el nombre y período de los cursos donde son propietarios de al menos un grupo. El modelo no incluye descripción del curso. Los grupos compartidos permanecen de solo consulta; para asignar estudiantes a un curso compartido se crea un grupo personal, sin modificar los grupos originales. En cada curso el docente puede buscar y asignar estudiantes activos, revisar el roster por grupo, las partidas, la puntuación promedio y el detalle individual ya disponible. Un estudiante puede estar matriculado en cursos distintos, pero no se duplica su matrícula activa dentro del mismo curso. Un estudiante sin partidas aparece con cero actividad y sin KPI. El acceso a cursos y grupos se valida también en el servidor.

La función reutiliza `cursos`, `cohortes` y `cursos_estudiantes`; no requiere tablas ni migraciones nuevas. La base Neon ya tiene unicidad por estudiante/cohorte y por curso/nombre de cohorte. El script existente `PortalDocente/Database/20261114_compartir_cohortes_docentes.sql` es para habilitar el acceso compartido, no para esta función. El esquema se administra en PostgreSQL; no ejecutes `dotnet ef database update` para este proyecto.

## Pruebas

Los datos sintéticos y el proveedor EF Core InMemory se usan únicamente en el proyecto de pruebas; no forman parte de la aplicación. Ejecuta:

```powershell
dotnet test .\PortalDocente.slnx
```
