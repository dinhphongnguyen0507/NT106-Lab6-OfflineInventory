using Lab6.Shared.DTOs;

namespace Client.Form
{
    public class FrmConflictResolution : System.Windows.Forms.Form
    {
        public string? SelectedChoice { get; private set; }

        public FrmConflictResolution(ConflictDto conflict)
        {
            Text = $"Xử lý xung đột đổi tên - {conflict.Sku}";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ClientSize = new Size(540, 270);

            var lblTitle = new Label
            {
                AutoSize = false,
                Location = new Point(20, 16),
                Size = new Size(500, 40),
                Font = new Font("Segoe UI", 10F, FontStyle.Bold),
                ForeColor = Color.DarkRed,
                Text = $"Phát hiện xung đột đổi tên cho mặt hàng {conflict.Sku}!\r\nHai chi nhánh đã đổi tên đồng thời từ phiên bản v{conflict.BaseNameVersion}."
            };

            var lblClient = new Label
            {
                AutoSize = false,
                Location = new Point(20, 70),
                Size = new Size(500, 44),
                BorderStyle = BorderStyle.FixedSingle,
                Padding = new Padding(6),
                BackColor = Color.AliceBlue,
                Text = $"Tên chi nhánh này đề xuất (Client - từ v{conflict.BaseNameVersion}):\r\n\"{conflict.ClientProposedName}\""
            };

            var lblServer = new Label
            {
                AutoSize = false,
                Location = new Point(20, 126),
                Size = new Size(500, 44),
                BorderStyle = BorderStyle.FixedSingle,
                Padding = new Padding(6),
                BackColor = Color.Honeydew,
                Text = $"Tên hiện tại trên Server (v{conflict.ServerNameVersion}):\r\n\"{conflict.ServerCurrentName}\""
            };

            var btnKeepClient = new Button
            {
                Location = new Point(20, 195),
                Size = new Size(240, 46),
                BackColor = Color.SteelBlue,
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
                Text = "Giữ tên của tôi (Client)"
            };
            btnKeepClient.Click += (_, _) =>
            {
                SelectedChoice = ConflictChoices.KeepClient;
                DialogResult = DialogResult.OK;
                Close();
            };

            var btnKeepServer = new Button
            {
                Location = new Point(280, 195),
                Size = new Size(240, 46),
                BackColor = Color.SeaGreen,
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
                Text = "Giữ tên trên Server"
            };
            btnKeepServer.Click += (_, _) =>
            {
                SelectedChoice = ConflictChoices.KeepServer;
                DialogResult = DialogResult.OK;
                Close();
            };

            Controls.AddRange([lblTitle, lblClient, lblServer, btnKeepClient, btnKeepServer]);
        }
    }
}
