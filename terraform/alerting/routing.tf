resource "grafana_message_template" "laneway" {
  name     = "Laneway"
  template = <<-EOT
    {{ define "laneway.title" }}{{ if eq .Status "firing" }}Firing{{ else }}Resolved{{ end }}: {{ .CommonLabels.alertname }}{{ end }}

    {{ define "laneway.alerts" }}{{ range .Alerts }}
    {{ .Labels.alertname }}{{ with .Labels.rulename }} for {{ . }}{{ end }}{{ if eq .Status "resolved" }}, resolved{{ end }}
    {{ with .Annotations.summary }}{{ . }}
    {{ end }}{{ range $ref, $value := .Values }}{{ if eq $ref "A" }}Value: {{ $value }}
    {{ end }}{{ end }}{{ with .Annotations.runbook_url }}Playbook: {{ . }}
    {{ end }}{{ end }}{{ end }}

    {{ define "laneway.telegram" }}{{ template "laneway.title" . }}
    {{ template "laneway.alerts" . }}{{ end }}
  EOT
}

locals {
  message_title    = "{{ template \"laneway.title\" . }}"
  message_body     = "{{ template \"laneway.alerts\" . }}"
  telegram_message = "{{ template \"laneway.telegram\" . }}"
}

resource "grafana_contact_point" "page" {
  name       = "Laneway page"
  depends_on = [grafana_message_template.laneway]

  oncall {
    url     = grafana_oncall_integration.page.link
    title   = local.message_title
    message = local.message_body
  }

  telegram {
    token   = var.telegram_bot_token
    chat_id = var.telegram_chat_id
    message = local.telegram_message
  }
}

resource "grafana_contact_point" "notify" {
  name       = "Laneway notify"
  depends_on = [grafana_message_template.laneway]

  email {
    addresses = [var.operator_email]
    subject   = local.message_title
    message   = local.message_body
  }

  telegram {
    token   = var.telegram_bot_token
    chat_id = var.telegram_chat_id
    message = local.telegram_message
  }
}

resource "grafana_notification_policy" "laneway" {
  contact_point   = grafana_contact_point.notify.name
  group_by        = ["grafana_folder", "alertname"]
  group_wait      = "30s"
  group_interval  = "5m"
  repeat_interval = "4h"

  policy {
    matcher {
      label = "alertname"
      match = "="
      value = "DatasourceError"
    }
    contact_point = grafana_contact_point.notify.name
  }

  policy {
    matcher {
      label = "tier"
      match = "="
      value = "page"
    }
    contact_point = grafana_contact_point.page.name
  }

  policy {
    matcher {
      label = "tier"
      match = "="
      value = "notify"
    }
    contact_point = grafana_contact_point.notify.name
  }
}
