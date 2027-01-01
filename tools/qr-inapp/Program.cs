using System.IO.MemoryMappedFiles;
using System.Security.Cryptography;

ApplicationConfiguration.Initialize();
using var window = new Form {
    Text = "Quick Resume Probe", ClientSize = new Size(840, 420),
    StartPosition = FormStartPosition.CenterScreen, BackColor = Color.FromArgb(25, 30, 40)
};
using var font = new Font("Segoe UI", 22);
var label = new Label { Dock = DockStyle.Fill, ForeColor = Color.White,
    TextAlign = ContentAlignment.MiddleCenter, Font = font };
window.Controls.Add(label);
var token = RandomNumberGenerator.GetInt32(100000, 1000000);
var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
    "Scarlett-QR-Tests", "Probe", Environment.ProcessId.ToString(), Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
File.WriteAllBytes(Path.Combine(root, "checkpoint.bin"), RandomNumberGenerator.GetBytes(256));
// Heartbeats stay in memory. The checkpoint deliberately contains no counter or session token.
using var map = MemoryMappedFile.CreateNew($"Local\\ScarlettProbe-{Environment.ProcessId}", 256);
using var state = map.CreateViewAccessor();
var nonce = Guid.Parse(Path.GetFileName(root)).ToByteArray();
state.WriteArray(16, nonce, 0, nonce.Length);
state.Write(8, token);
long counter = 0;
using var timer = new System.Windows.Forms.Timer { Interval = 200 };
timer.Tick += (_, _) => {
    state.Write(0, ++counter);
    label.Text = $"Quick Resume  /  {token}\n\nUnsaved progress   {counter}\n\nSuspend and resume from Scarlett";
};
timer.Start();
Application.Run(window);
