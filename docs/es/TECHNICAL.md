# Cómo controla cada ratón su propia ventana

Imagina dos lienzos uno junto al otro. A mantiene pulsado el botón izquierdo para dibujar y B gira la rueda en el otro lienzo. Cuando A suelta el botón, B debe conservar tanto su posición como el destino de la rueda. Para conseguirlo, el programa resuelve tres preguntas en cada operación.

1. ¿Qué dispositivo o conexión generó el evento?
2. ¿A qué ratón corresponde y sobre qué control pulsó ese ratón la última vez?
3. ¿Sigue existiendo la ventana de destino? ¿Hay otra ventana que cubra la punta del puntero?

## 1. Del dispositivo o la conexión al puntero

En el modo **Dispositivos**, [CaptureSurface](../../src/Desktop/CaptureSurface.cs) recibe `WM_INPUT` en primer plano. [RawDevices](../../src/Input/RawDevices.cs) extrae el identificador del dispositivo, su tipo, la posición y el estado de los botones. Al emparejar un dispositivo se guardan su tipo y una huella de su ruta. Al iniciar la sesión se busca en la lista de dispositivos actuales el identificador que Windows le ha asignado esta vez.

[Bindings](../../src/Input/Bindings.cs) reserva dos posiciones contiguas para cada ratón y su teclado opcional. [DeviceRouter](../../src/Input/DeviceRouter.cs) usa el identificador del dispositivo para localizar su posición, comprobar el tipo de entrada y recuperar el puntero y el estado del teclado correspondientes. Si quitas C, D conserva su letra. Si un dispositivo está desconectado o asignado dos veces, la sesión no se inicia.

En **Ratones extra**, la consola crea una sesión para cada ratón. El teclado y el SDK comparten la lógica de movimiento y clics. Solo uno de los dos puede controlar el mismo ratón en un momento dado. El control con teclado termina cuando seleccionas otro ratón o la consola pierde el foco.

## 2. Cómo se mantiene un arrastre independiente

[PointerLane](../../src/Desktop/PointerLane.cs) conserva la posición dentro del área cliente, los botones pulsados, el control que está bajo el puntero, el que recibió el inicio del arrastre, el historial de dobles clics y el destino de las teclas. [Session](../../src/Service/Session.cs) combina el identificador del proceso y el de la ventana para crear un mutex con nombre que impide asignar dos ratones a la misma ventana.

| Evento | Lienzo A | Lienzo B |
| --- | --- | --- |
| A pulsa el botón izquierdo sobre el lienzo. | Se registra el control donde pulsó. | Sigue igual. |
| B gira la rueda hacia abajo. | El botón izquierdo sigue pulsado. | El control bajo B recibe el mensaje de la rueda. |
| A pasa por otro control de su ventana. | El arrastre sigue dirigido al control inicial. | Sigue igual. |
| Otra ventana tapa el puntero A durante el arrastre. | Se cancela el arrastre para evitar que soltar el botón produzca un clic. | Su sesión independiente sigue activa. |

Los dispositivos físicos comparten un espacio de trabajo en primer plano. Si un dispositivo emparejado se desconecta, el espacio pierde el foco o cambia la configuración de pantalla, se cierra todo el espacio de trabajo para restablecer la entrada normal. En **Ratones extra**, cerrar una ventana de destino solo detiene el ratón asociado.

## 3. Clics precisos durante movimientos rápidos

Un dispositivo con una frecuencia de sondeo alta puede notificar muchos desplazamientos entre dos fotogramas. [MotionStream](../../src/Input/MotionStream.cs) registra por separado la hora del último envío y el movimiento pendiente de cada dispositivo.

- El primer movimiento después de una pausa se envía enseguida. Los siguientes se agrupan en intervalos de unos 2 ms. Se suman los desplazamientos relativos y se conserva el valor más reciente de las coordenadas absolutas.
- Un temporizador envía el último desplazamiento aunque el ratón se detenga y no llegue ningún otro evento.
- Antes de procesar un botón, la rueda o una tecla se envía todo el movimiento pendiente. Si el ratón se desplaza 3 píxeles a la derecha, luego 5 más y después hace clic, el clic debe incluir los 8 píxeles recorridos.

Los 2 ms corresponden al intervalo de agrupación. La latencia real depende también de la frecuencia de actualización del monitor, de cómo reparte Windows el tiempo de ejecución y de la rapidez con la que el programa de destino procesa los mensajes.

## 4. Dibujar el cursor y entregar la entrada al control correcto

[WindowTarget](../../src/Desktop/WindowTarget.cs) guarda el identificador de la ventana, el proceso, el hilo y el nombre de la clase. Vuelve a comprobarlos en cada operación. Si la ventana pasa a primer plano o comparte el hilo de interfaz con la ventana que lo ocupa, el puntero se pausa para que el usuario pueda actuar directamente.

Cada ratón se mueve en coordenadas del área cliente de su ventana. [Win](../../src/Interop/Win.cs) convierte la posición a coordenadas de pantalla, comprueba el orden de las ventanas y las posibles obstrucciones, y localiza el control hijo bajo el puntero. Los mensajes ordinarios del ratón usan coordenadas relativas al área cliente del control receptor. Los de la rueda usan coordenadas de pantalla. Cuando `PostMessage` devuelve un resultado positivo, el mensaje ha entrado en la cola. La aplicación de destino todavía puede ignorarlo.

[CursorSprite](../../src/Desktop/CursorSprite.cs) muestra el puntero en una ventana transparente por la que pasan los clics. [CursorPainter](../../src/Cursors/CursorPainter.cs) elige la imagen según la densidad de píxeles, la función del cursor y el fotograma de la animación. Alinea el punto activo con el lugar del clic sin mover el cursor del sistema.

## 5. Controlar varios ratones desde un programa local

[LocalPointer](../../src/Service/LocalPointer.cs) crea para cada ratón extra una canalización de Windows con un nombre aleatorio. Cada canalización acepta una sola conexión del mismo usuario de Windows. Las solicitudes se ejecutan en orden en el hilo de la interfaz. El cliente solo puede operar en el destino elegido previamente. El SDK carece de comandos para seleccionar ventanas, capturar la pantalla, leer el teclado o enviar texto.

Cuando se pierde la conexión se liberan los botones. Si un botón permanece pulsado unos 1,8 segundos sin una acción válida, el servidor cancela la pulsación e invalida el cliente. Consultar el estado no prolonga ese plazo. Al detener el ratón y volver a crearlo se genera otro nombre de conexión. Si vence el tiempo de espera de un clic, evita reenviarlo automáticamente.

Consulta el [SDK para Node.js](SDK.md) para ver el protocolo y probar el ejemplo con varias ventanas.

## 6. Repetir las pruebas

Ejecuta `.\scripts\Verify.ps1 -Motion -Sdk` desde la raíz del proyecto. Las pruebas crean sus propias ventanas y generan datos de entrada sintéticos.

| Qué se comprueba | Pruebas |
| --- | --- |
| 48 canales de entrada, estado de botones, varios monitores y canalizaciones simultáneas | [MultiPointerChecks](../../tests/MultiPointerChecks.cs) |
| Añadir ratones sucesivamente, detener uno y mantener las demás conexiones al cerrar una ventana | [MultiPanel](../../tests/MultiPanel.cs) |
| Cancelar y volver a abrir lienzos, dibujar en paralelo con tres clientes del SDK | [MultiplePads](../../tests/MultiplePads.cs) |
| Movimientos de alta frecuencia, último desplazamiento y cancelación del arrastre ante una obstrucción | [Motion](../../tests/Motion.cs) y [RoutedMotion](../../tests/RoutedMotion.cs) |

Para probar el espacio de trabajo con entrada en primer plano, compila las versiones ligera y portátil, cierra la consola y guarda el trabajo pendiente. Ejecuta `.\scripts\Verify.ps1 -Interactive -Smoke -PortableSmoke` y deja libres el teclado y el ratón hasta que termine. Esta serie toma el control del primer plano durante unos instantes para probar la interacción entre ventanas y abrir las dos versiones compiladas.

[Volver a la página principal](README.md)
