# Jira → Notion (en un solo sentido)

Este programa copia las tareas de tu tablero de Jira a una base de datos de Notion.
Solo **lee** Jira: nunca cambia nada allá. En Notion puedes mover las tarjetas como quieras
con tu propia columna **"Mi estado"**, y el programa nunca la toca.

## Lo que necesitas (una sola vez)

1. **.NET 10 SDK**: descárgalo de https://dotnet.microsoft.com/download e instálalo.

2. **Token de Jira**: entra a https://id.atlassian.com/manage-profile/security/api-tokens,
   toca **"Crear token de API"** (el normal, no el que dice "con alcances"), ponle un nombre,
   elige cuánto dura (máximo 1 año) y copia el token. Cuando venza, creas otro y lo cambias aquí.

3. **Conexión de Notion**: entra a https://app.notion.com/developers/connections,
   toca **"Nueva conexión"**, ponle un nombre, elige **API token** y créala.
   Copia el token desde la pestaña **Configuración**.
   (Necesitas ser dueño del espacio de trabajo en Notion.)

4. **La base de datos en Notion**:
   - Crea una página nueva y adentro una base de datos vacía (tipo tabla).
   - Agrégale una columna llamada exactamente **Mi estado**, de tipo **Estado**.
     Ponle las opciones que quieras (por ejemplo: Por hacer, Haciendo, Hecho).
   - Dale acceso a tu conexión: arriba a la derecha, `•••` → **Conexiones** → **+ Agregar conexión** → busca la que creaste.
   - Copia el enlace de la base de datos (`•••` → Copiar enlace).

   Las demás columnas (Clave Jira, Estado Jira, Responsable, Prioridad, Enlace Jira)
   las crea el programa solito la primera vez.

5. **Llena `appsettings.json`**:
   - `SiteUrl`: la dirección de tu Jira, por ejemplo `https://miempresa.atlassian.net`
   - `Email`: el correo con el que entras a Jira
   - `ApiToken`: el token del paso 2
   - `Jql`: qué tareas traer. La clave del proyecto es lo que va antes del número en tus tareas
     (si tus tareas se llaman `TSTJK-12`, la clave es `TSTJK`).
   - `IntegrationToken`: el token de Notion del paso 3
   - `DatabaseUrlOrId`: el enlace del paso 4

   No le pases este archivo a nadie: tiene tus tokens.

## Cómo usarlo

Abre una terminal en esta carpeta y escribe:

```
dotnet run
```

Luego, en Notion, agrega una vista **Tablero** a la base de datos y agrúpala por **Mi estado**.
Ahí arrastras las tarjetas como quieras.

## Que se actualice solo

- **Fácil**: en `appsettings.json` pon `"MinutesBetweenSyncs": 10` y deja la ventana abierta.
  Se actualiza cada 10 minutos. Para pararlo: `Ctrl + C`.
- **Sin ventana abierta**: compílalo una vez con `dotnet publish -c Release -o publicado`
  y programa `publicado\JiraANotion.exe` en el **Programador de tareas de Windows**
  (deja `MinutesBetweenSyncs` en 0 y copia tu `appsettings.json` dentro de `publicado`).

## Bueno saber

- Si una tarea cambia en Jira (nombre, estado, responsable, prioridad), la tarjeta se actualiza en Notion.
  Tu "Mi estado" se queda como lo dejaste.
- Si borras una tarjeta en Notion, vuelve a aparecer en la siguiente vuelta mientras siga en Jira.
- Si una tarea se borra en Jira, la tarjeta se queda en Notion; bórrala tú si ya no la quieres.
- Si algo falla, el programa te dice qué revisar (token, enlace, permisos).

## Licencia

Este proyecto usa la licencia MIT. Mira el archivo [LICENSE](LICENSE).
