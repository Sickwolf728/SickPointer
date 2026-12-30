# SICK Pointer

[简体中文](../../README.md) · [English](../en/README.md) · [日本語](../ja/README.md) · [한국어](../ko/README.md) · Español

**Usa varios ratones a la vez en un mismo PC con Windows.** Mientras dibujas en el lienzo de la izquierda con un ratón, puedes hacer clic o desplazar el contenido de la ventana de la derecha con otro. Cada puntero conserva su posición, el estado de sus botones y su aspecto.

[Descargar la versión portátil para Windows x64](https://github.com/Sickwolf728/SickPointer/releases/download/v0.6.0/SickPointer-win-x64-portable.zip) · [Versiones y sumas de verificación](https://github.com/Sickwolf728/SickPointer/releases) · [Guía rápida](QUICKSTART.txt) · [Diseño técnico](TECHNICAL.md) · [SDK para Node.js](SDK.md)

![En la consola, el puntero verde A y el naranja B se separan y se mueven a ambos lados de la pantalla](SickPointer.gif)

## Elige un modo

| ¿Qué tienes a mano? | Opción de la consola | Cómo se usa |
| --- | --- | --- |
| Un ratón | **Dos punteros** | Dibuja a la izquierda mientras el otro puntero dibuja, hace clic y usa la rueda a la derecha. |
| Un ratón y un teclado | **Ratones extra** | Sigue usando el ratón del sistema y dirige otro puntero con el teclado en una segunda ventana visible. |
| Varios ratones y teclados | **Dispositivos** | Asigna a cada ratón una ventana distinta y, si quieres, un teclado propio. Varias personas pueden arrastrar objetos o escribir a la vez. |
| Un programa local | **Ratones extra → Copiar nombre** | Abre una conexión por ventana y ejecuta varios clientes en paralelo. |

La aplicación permite añadir ratones sin un límite predefinido. Cada uno necesita su propia ventana. La cantidad que puedes usar en la práctica depende de los dispositivos que distinga Windows, las ventanas visibles, el espacio en pantalla y los recursos del equipo.

En **Cursores** puedes elegir la imagen, el tamaño y la etiqueta de cada puntero. También puedes importar archivos CUR, ANI o ZIP y carpetas para crear tus propios esquemas.

## Primera prueba

1. Descomprime la [versión portátil](https://github.com/Sickwolf728/SickPointer/releases/download/v0.6.0/SickPointer-win-x64-portable.zip) y ejecuta `SickPointer.exe`. Si ya tienes instalado .NET 8 Desktop Runtime, también puedes usar la [versión ligera](https://github.com/Sickwolf728/SickPointer/releases/download/v0.6.0/SickPointer-win-x64-release.zip).
2. La consola usa el idioma de Windows si está disponible y el inglés en los demás casos. Elige **Español** en la barra superior o **Sistema** para volver al idioma de Windows. La aplicación guarda la preferencia en el equipo. Si la consola está inactiva, el idioma cambia al instante. Si hay un ratón activo, un emparejamiento o una búsqueda de cursores en curso, cambia al volver a abrir la aplicación.
3. En **Ratones extra**, deja seleccionado **Nuevo lienzo** y pulsa dos veces **＋ Crear ratón**. Coloca los dos lienzos uno junto al otro y mantén la consola en primer plano.
4. Selecciona el primer ratón y pulsa **Con teclado**. Muévelo con las flechas y mantén pulsada la barra espaciadora mientras lo mueves para dibujar. Pulsa Esc y prueba con el segundo.
5. Pulsa **Detener** en la primera fila. El segundo ratón conservará su número, su posición y su nombre de conexión.

![Cinco ratones extra con sus propias ventanas. Está seleccionado el tercero y se ha ocultado el nombre de la conexión](Independent.png)

**Pulsa Ctrl + Alt + F9 para detener todos los ratones de la consola y recuperar el control normal.** El modo **Dispositivos** captura temporalmente la entrada en primer plano. También puedes salir de ese modo con Esc o F12. Al dirigir el puntero con el teclado, usa la barra espaciadora para el botón izquierdo, X para el derecho y Re Pág / Av Pág para la rueda.

## Cómo funciona

El escritorio de Windows tiene un único cursor del sistema. SICK Pointer mantiene por separado el estado de cada puntero y decide dónde dibujarlo y a qué control enviar cada acción. Así, cuando A suelta el botón izquierdo, B puede seguir arrastrando un objeto.

```mermaid
flowchart TD
    A["Ratones y teclados físicos · Raw Input"] --> B["Identificar el dispositivo y dirigir la entrada"]
    C["Teclado o SDK local"] --> D["Seleccionar el puntero por conexión"]
    B --> E["Un PointerLane por ratón"]
    D --> E
    E --> F["Verificar la identidad, el foco y la visibilidad de la ventana"]
    F --> G["Localizar el control y enviarle mensajes Win32"]
    F --> H["Dibujar en una capa transparente según los PPP y el punto activo"]
```

- **Movimiento.** El programa agrupa los desplazamientos consecutivos de cada dispositivo en intervalos breves. Antes de procesar un botón o la rueda, envía el movimiento pendiente para que el clic se produzca en la posición correcta.
- **Arrastres independientes.** Cada ratón recuerda los botones pulsados, el control donde comenzó el arrastre, el historial de dobles clics y el destino del teclado. Si se cierra o se cubre la ventana, o si se pierde la conexión, la aplicación revisa las operaciones afectadas y las cancela cuando corresponde.
- **Conexión local.** Cada ratón extra usa una canalización de Windows con un nombre aleatorio. Tú eliges la ventana en la consola. El cliente solo puede controlar el puntero asignado a esa conexión. Todo funciona sin servicios de red.

[Explorar el diseño y el código fuente](TECHNICAL.md) · [Dibujar en varios lienzos con un solo comando](SDK.md)

## Compatibilidad y privacidad

- Probado en Windows 11 x64. Funciona con permisos de usuario estándar y sin instalar controladores adicionales.
- La ventana debe aceptar mensajes estándar de Win32. Es posible que los juegos con entrada exclusiva, las aplicaciones con permisos elevados y los controles que consultan la posición real del cursor ignoren los mensajes. Empieza por los lienzos de práctica.
- El teclado físico permite introducir letras del alfabeto inglés, números y signos de puntuación, además de usar teclas básicas de edición. Los métodos de entrada de chino y los atajos del sistema quedan fuera de la compatibilidad actual.
- Los emparejamientos, los esquemas de cursores y el índice de archivos locales se guardan en `%LOCALAPPDATA%\SickPointer`. Solo los procesos del mismo usuario de Windows pueden conectarse a las canalizaciones. Mantén en privado los nombres de conexión activos y oculta tanto esos nombres como los títulos de las ventanas antes de compartir capturas.

## Compilar desde el código fuente

Instala el SDK de .NET 8 y PowerShell 7 en Windows x64. Para ejecutar los ejemplos de JavaScript o las pruebas del SDK, instala también Node.js 18 o posterior. Ejecuta los siguientes comandos desde la raíz del proyecto.

```powershell
.\scripts\Build.ps1                 # Versión ligera
.\scripts\Build.ps1 -SelfContained  # Versión portátil con el entorno de ejecución
.\scripts\Verify.ps1 -Motion -Sdk   # Entrada, interfaz, canalizaciones, movimiento y SDK
```

Los ejecutables se generan en `release` y `portable`. Los archivos ZIP quedan en la raíz del proyecto. Las pruebas usan entradas simuladas en 48 ventanas reales de Windows y verifican la independencia de 48 canalizaciones locales. Para determinar cuántos dispositivos físicos puedes usar y con qué rendimiento, haz una prueba en tu equipo.
