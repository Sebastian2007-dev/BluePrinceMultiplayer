"""Wandelt portrait.png in das neutrale Bild für den Streamer-Modus: python portrait.py
Schreibt Portrait.bin (192x192, RGBA, unterste Zeile zuerst wie in Unity) in den Mod."""
import os
from PIL import Image

SIZE = 192
here = os.path.dirname(os.path.abspath(__file__))
image = Image.open(os.path.join(here, 'portrait.png')).convert('RGBA').resize((SIZE, SIZE), Image.LANCZOS)
with open(os.path.join(here, '..', '..', 'src', 'BluePrinceMultiplayer', 'Portrait.bin'), 'wb') as file:
    file.write(image.transpose(Image.FLIP_TOP_BOTTOM).tobytes())
