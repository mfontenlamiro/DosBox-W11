# Dark Forces HD (experimental)

Herramienta para jugar **STAR WARS: Dark Forces** (1995) a **3840×2160 (4K)** con texturas y sprites
en alta resolución, sin tocar niveles, enemigos ni mecánicas.

## Por qué no con DOSBox

El Dark Forces de DOS dibuja siempre a 320×200. DOSBox solo puede estirar esa imagen (con filtros o
shaders), nunca dibujar más píxeles. Para un 4K real hace falta un motor que dibuje la escena a esa
resolución: **[The Force Engine](https://theforceengine.github.io/)** (TFE), una reimplementación libre
(GPL) del motor Jedi original. Juega los mismos archivos del juego con la misma lógica, IA y armas,
pero con un renderizador por GPU, resolución libre, pantalla panorámica y color verdadero.

Lo que añade esta herramienta encima de TFE:

| Qué | Cómo |
| --- | --- |
| Resolución 4K y panorámica | Ajustes de TFE (ver abajo) |
| Texturas de paredes, suelos, techos, señales y puertas al doble de resolución | `enhanced.gob` (generado) |
| Enemigos, objetos y efectos (sprites) al doble de resolución | `enhanced.gob` (generado) |
| Colores correctos nivel a nivel (cada nivel tiene su paleta) | mod `Dark Forces HD` |
| Color verdadero, filtrado, mipmaps, anisotrópico, bloom | Ajustes de TFE |

Las imágenes HD se hacen a partir de **tu propia copia** del juego: cada textura y cada fotograma de
cada sprite se reescala ×4 con la red neuronal Real-ESRGAN y se reduce a ×2 (el tamaño que admite TFE),
manteniendo las texturas sin costuras al repetirse, los bordes de las zonas transparentes limpios y los
píxeles que brillan en la oscuridad (luces, pantallas) como luminosos.

## Instalación con DOSBox W11 (lo más fácil)

1. Añade Dark Forces a la biblioteca como cualquier otro juego.
2. En la página del juego, en la tarjeta **4K with The Force Engine**, activa el interruptor.
3. Pulsa **Install HD pack…** y elige `DarkForcesHD-pack.zip`.
4. Pulsa **PLAY**. La primera vez, el lanzador descarga The Force Engine, lo configura a 4K con las
   texturas HD y abre el juego con el mod *Dark Forces HD* ya cargado.

Si cambias algún ajuste dentro de TFE, el lanzador lo respeta: los ajustes 4K solo se escriben la
primera vez.

## Instalación manual

1. Instala The Force Engine para Windows desde <https://theforceengine.github.io/downloads.html>
   (o su versión más reciente de GitHub).
2. Copia los archivos del juego en una carpeta, por ejemplo `C:\Games\DarkForces`
   (`DARK.GOB`, `SOUNDS.GOB`, `SPRITES.GOB`, `TEXTURES.GOB` y la carpeta `LFD`).
3. Extrae el zip del pack **en esa misma carpeta**. Quedarán `enhanced.gob` junto a `DARK.GOB` y la
   carpeta `Mods\DarkForcesHD` (TFE busca mods también en la carpeta del juego).
4. Abre TFE. En **Settings → Game** indica la carpeta del juego si no la encuentra solo.

## Ajustes para 4K

En **Settings → Graphics**:

- **Fullscreen**: activado.
- **Widescreen**: activado (primero, porque cambia la lista de resoluciones).
- **Virtual Resolution → Standard Resolution**: `2160p`, que con *Widescreen* es 3840×2160 (sin él
  sería 2880×2160, en 4:3). Si tu monitor es 4K también vale *Match Window*.
- **Renderer**: `GPU / OpenGL`.
- **Color Mode**: `True Color` (necesario para las texturas HD).
- **Texture Filtering**: *Enable Bilinear Filter* y *Enable Mipmapping* activados,
  *Bilinear Sharpness* alrededor de 0,75 y *Anisotropic Filter Quality* al máximo.
- **Bloom**: activado (las luces y pantallas brillan con un halo suave).
- **Sky Render Mode**: `Cylinder` (cielo sin deformarse al mirar arriba y abajo).
- **Vsync**: a tu gusto.

En **Settings → Enhancements** debe aparecer *"Enhanced.gob found."*. Activa:

- **Use HD Textures**
- **Use HD Sprite**

Deja *Use HD HUD* y *Use HD Cutscenes* desactivados: este pack no trae HUD ni vídeos HD (necesitan
archivos de la edición Remaster), y el juego usa entonces los originales.

## Jugar

En el menú principal de TFE, **Mods → Dark Forces HD → PLAY**. Así se aplican los arreglos de color
por nivel. Cada nivel tiene su propia paleta, y unas pocas imágenes cambian de color según el nivel:
sobre todo explosiones, disparos y lámparas, y casi todo en Gromas (minas de tono rojizo). En esos casos
se usa la imagen original en lugar de la HD para que el nivel conserve su aspecto. Los enemigos
habituales (soldados de asalto, oficiales, comandos…) se ven en HD en todos los niveles menos Gromas.

También puedes jugar directamente sin el mod: todo se ve en HD, pero en esos casos algunos efectos y
objetos pueden salir con los colores de la base imperial en lugar de los del nivel.

Si quieres la experiencia original en cualquier momento: *Color Mode* `8-bit` o desactiva
*Use HD Textures* / *Use HD Sprite*. No hace falta borrar nada.

## Generar el pack tú mismo

El pack se genera con los scripts de esta carpeta (Python 3.10 o más reciente):

```bash
pip install numpy pillow ncnn
```

Descarga `realesrgan-ncnn-vulkan-20220424-windows.zip` (o la versión `-ubuntu` / `-macos`) de
<https://github.com/xinntao/Real-ESRGAN/releases/tag/v0.2.5.0> y extrae su carpeta `models`.

```bash
python build_pack.py "C:\Games\DarkForces" salida --models ruta\a\models
```

```bash
python verify_pack.py "C:\Games\DarkForces" salida\enhanced.gob
```

`build_pack.py` tarda alrededor de una hora en un procesador de 4 núcleos (la red se ejecuta en CPU).
`verify_pack.py` reconstruye cada imagen tal y como la lee TFE y la compara con la original: detecta
tamaños, número de fotogramas u orientación incorrectos.

| Archivo | Qué hace |
| --- | --- |
| `jedi.py` | Lee los formatos del motor Jedi: GOB, BM, PAL, CMP, LEV, O, WAX, FME |
| `gamedata.py` | Carga el juego y calcula los colores de cada nivel como los ve el renderizador GPU |
| `convert.py` | Convierte entre imágenes del juego y los formatos HD de TFE (`.RAW`, `.FXX`, `.WXX`) |
| `upscale.py` | Real-ESRGAN con ncnn en CPU, con bordes repetidos para texturas sin costuras |
| `build_pack.py` | Genera `enhanced.gob` y el mod `Dark Forces HD` |
| `verify_pack.py` | Comprueba el pack generado |

### Formatos HD de The Force Engine

- **Texturas** (`NOMBRE.RAW` para `NOMBRE.BM`): RGBA de 8 bits, exactamente el doble de ancho y alto,
  filas de arriba abajo; las texturas animadas llevan todos sus fotogramas seguidos.
- **Sprites** (`NOMBRE.FXX` para `.FME`, `NOMBRE.WXX` para `.WAX`): un entero con el número de celdas,
  el número de píxeles de cada celda (4 × ancho × alto originales) y los píxeles RGBA de cada celda,
  filas de arriba abajo y cada fila invertida de derecha a izquierda. Las celdas de un WAX van en el
  orden en que TFE las encuentra recorriendo animaciones, vistas y fotogramas.
- **Alfa**: 0 = transparente, 255 = normal, cualquier otro valor = luminoso (no le afecta la luz).
- **`MOD_CONF.txt`**: por cada `NIVEL.LEV`, listas `BM`, `FME` y `WAX` de imágenes HD que no se usan
  en ese nivel. TFE solo lo lee desde un mod.

## Uso personal

El pack contiene imágenes derivadas del juego original, que es propiedad de Disney/Lucasfilm. Es para
uso personal con tu copia del juego: no lo compartas ni lo subas a ningún sitio.
