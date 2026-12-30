# API local para varios ratones · v1

En **Ratones extra**, elige una ventana que se ejecute con permisos de usuario estándar y pulsa **＋ Crear ratón**. Selecciona la fila correspondiente y pulsa **Copiar nombre**. Puedes añadir más ventanas y conectar o detener cada ratón por separado.

La conexión se mantiene en el equipo. La consola determina qué ventana corresponde a cada ratón. El cliente solo puede enviar acciones del ratón a ese destino. No puede cambiar de ventana, capturar imágenes, leer el teclado ni enviar texto. El SDK requiere Node.js 18 o posterior en Windows y solo usa módulos integrados.

## Probar en un lienzo

1. Deja seleccionado **Nuevo lienzo** y pulsa **＋ Crear ratón**.
2. Mantén el lienzo visible y deja la consola u otra aplicación en primer plano. Coloca el terminal donde no tape el lienzo.
3. En el directorio que contiene la carpeta `sdk`, ejecuta este comando. Sustituye el argumento completo por el nombre de conexión que has copiado.

```powershell
node .\sdk\practice.cjs SickPointer-sustituye-por-el-nombre-completo
```

Puedes pasar varios nombres separados por espacios. El ejemplo comprueba el indicador `practice` del servidor en cada conexión y solo actúa sobre los lienzos creados por la consola. Si todo va bien, los contadores de cada título aumentarán en un trazo, un clic y dos pasos de rueda.

## Usar el SDK en tu programa

```js
const { Pointer } = require('./sdk/pointer.cjs');

async function draw(name) {
  const pointer = await Pointer.connect(name);
  try {
    const s = await pointer.status();
    if (!s.practice) throw new Error('Este ejemplo solo funciona en lienzos de práctica');
    await pointer.move(Math.floor(s.width * .3), Math.floor(s.height * .4));
    await pointer.down();
    await pointer.moveBy(20, 10);
    await pointer.up();
  } finally {
    pointer.close();
  }
}
```

Cada ratón admite un solo cliente a la vez. Para operar en varias ventanas en paralelo, crea una instancia de `Pointer` por ratón. En cada instancia, espera con `await` a que termine una operación antes de enviar la siguiente. Realiza toda la secuencia de pulsar, arrastrar y soltar en la misma conexión.

El SDK espera hasta 2,5 segundos por solicitud. Ante un error, detén la secuencia y comprueba el estado del destino antes de continuar. Evita repetir un clic automáticamente.

## Protocolo

La canalización con nombre de Windows sigue el formato `\\.\pipe\SickPointer-<32 dígitos hexadecimales en minúscula>`. Pasa a `Pointer.connect` únicamente el nombre que comienza por `SickPointer-`, sin la ruta de la canalización. Cada objeto JSON usa UTF-8 sin BOM y termina en LF. El servidor admite solicitudes de hasta 2048 bytes, incluido el LF. El cliente de Node.js limita sus envíos a 1024 bytes.

Solo el mismo usuario de Windows puede conectarse. Otros programas que se ejecutan con tu cuenta también pueden intentar acceder. Mantén la conexión activa únicamente mientras la necesites en un entorno de confianza.

| Solicitud | Efecto |
| --- | --- |
| `{"op":"status"}` | Devuelve el tamaño del área cliente, la posición del ratón, la máscara de botones y el indicador de práctica. |
| `{"op":"move","x":120,"y":80}` | Mueve el ratón a una posición en píxeles físicos del área cliente. Rechaza los puntos fuera de sus límites. |
| `{"op":"moveBy","dx":10,"dy":-3}` | Desplaza el ratón desde su posición actual y lo detiene en el borde de la ventana. |
| `{"op":"down","button":"left"}` | Mantiene pulsado un botón. Admite `left`, `right` y `middle`. El valor predeterminado es `left`. |
| `{"op":"up","button":"left"}` | Suelta el botón indicado. |
| `{"op":"click","button":"left"}` | Pulsa y suelta una vez en la posición actual. |
| `{"op":"scroll","ticks":-1}` | Gira la rueda entre 1 y 10 pasos. Un valor negativo desplaza hacia abajo y uno positivo hacia arriba. |
| `{"op":"release"}` | Cancela la operación y suelta todos los botones de esta conexión. |

Una respuesta correcta puede tener esta forma.

```json
{"ok":true,"v":1,"practice":true,"width":428,"height":496,"x":120,"y":80,"buttons":0,"error":""}
```

Las coordenadas parten de la esquina superior izquierda `(0, 0)` del área cliente y excluyen los bordes y la barra de título. En `buttons`, el botón izquierdo vale 1, el derecho 2 y el central 16. Para el movimiento o los clics, `ok` indica que el mensaje se puso en la cola de Windows. La aplicación de destino puede ignorarlo. Si se produce un error, consulta `error`. Los demás campos podrían faltar.

## Foco, tiempos de espera y desconexión

- Al pasar la ventana de destino a primer plano, el ratón cede el control. Los clics se bloquean en las zonas tapadas. Si otra ventana cubre el puntero durante un arrastre o cambia la geometría de la ventana, se cancela el arrastre y la sesión puede detenerse.
- Al desconectarse el cliente se sueltan los botones. La conexión se cierra tras 30 segundos de inactividad.
- Si mantienes un botón pulsado unos 1,8 segundos sin realizar una acción válida, el servidor cancela la pulsación e invalida el cliente. Consultar el estado no prolonga el plazo. Cierra el cliente anterior y vuelve a conectarte. Si detienes el ratón desde la consola, caduca el nombre de conexión.
- El teclado y el cliente del SDK se turnan para controlar cada ratón. **Detener** en una fila libera solo ese ratón. **Ctrl + Alt + F9** detiene todos los ratones de la consola. Cada uno requiere una ventana propia. La consola rechaza la asignación de una ventana que ya esté en uso.
